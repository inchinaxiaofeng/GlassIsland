"""Read a pinned Agent Mail team mailbox. Embedded in Clawd Island for Windows."""
import base64
import contextlib
import inspect
import json
from pathlib import Path
import re
import sys


def require(ok):
    if not ok:
        raise ValueError("Invalid team mailbox")


def client_version(version, protocol):
    # Only stable 1.x clients with the known message protocol. Runtime
    # capabilities, including pull-only support, are checked independently.
    require(protocol == "0.1" and isinstance(version, str)
            and re.fullmatch(r"1\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)", version))
    value = tuple(map(int, version.split(".")))
    require(value >= (1, 1, 1))
    return value


def binding(client, alias):
    # No PATH discovery, ambient site-packages, automatic mounting or enrollment.
    root = Path(client)
    require(root.is_absolute() and root.drive.endswith(":") and root.resolve() == root
            and (root / "agent_mail" / "__init__.py").is_file())
    sys.path.insert(0, str(root))
    from agent_mail import __version__, PROTOCOL_VERSION, mailboxes as mb, team
    from agent_mail.exchange import Exchange
    from agent_mail.team_delivery import VerifiedInbox
    client_version(__version__, PROTOCOL_VERSION)
    require(team.DIRECTORY == "amail:directory:v1"
            and callable(getattr(team, "verify_messages", None))
            and callable(getattr(VerifiedInbox, "_verified_blob", None)))
    box = mb.get(alias)
    require(team.address(box["me"]) and box["alias"] == alias
            and not any(box.get(k) for k in ("observe", "joining", "mounting", "session")))
    owner = box["me"].split("@")[1]
    identities = sorted(set(mb.senders(box)))
    require(all(team.address(a) and a.split("@")[1] == owner for a in identities))
    store = mb.open_box(box)
    meta = store._read_json(store.meta_path)
    require(meta.get("external") is True and meta.get("addressing") in team.MODES
            and meta["addressing"] in ("github-agent-v1", "github-agent-v2")
            and meta.get("store_id") == box["store_id"]
            and meta.get("repository_id") == box["repository_id"])
    config = {key: box[key] for key in ("alias", "repository", "repository_id", "store_id", "me")}
    config.update(client=str(root), python=sys.executable, identities=identities)
    return config, Exchange(box, store)


def anchor(ex):
    from agent_mail.exchange import META
    require(not ex.anchor.is_symlink())
    verified = ex.store._read_json(ex.anchor)
    require(verified.get("verified_store") == ex.box["store_id"] and verified.get("head")
            and ex.box["me"].split("@")[1] in verified["keys"] and META in verified["files"])
    return verified


def snapshot(ex, verified):
    from agent_mail.exchange import META
    from agent_mail.team_delivery import VerifiedInbox
    inbox = VerifiedInbox(ex.store)
    # Reject partial snapshots too. A missing directory entry can affect scope.
    require(inbox.files == verified["files"] and inbox.local
            and {"messages/" + path.name for _, path in inbox.messages.values()}
            == inbox.files.keys() - {META})
    return inbox


def cursor(inbox, identity):
    from agent_mail import mailboxes as mb
    require(inbox.cursors_dir.is_dir())
    read, archived = set(), set()
    for path in inbox.cursors_dir.glob(inbox._cursor_token(identity) + "__*.json"):
        require(not path.is_symlink())
        state = inbox._read_json(path)
        require(state.get("agent_id") == identity)
        for key in ("read_ids", "acked_ids", "archived_ids"):
            ids = state[key]
            require(isinstance(ids, list) and all(isinstance(i, str) and mb.ID.fullmatch(i) for i in ids))
            (archived if key == "archived_ids" else read).update(ids)
    return read, archived


def rows(inbox, identities, team, selected=""):
    cursors = {a: cursor(inbox, a) for a in inbox.local.intersection(identities)}
    require(cursors)
    visible = {}
    for mid, (msg, _) in inbox.messages.items():
        if (team.DIRECTORY in msg.refs or msg.cc or len(msg.to) != 1
                or not team.address(msg.to[0]) or not team.address(msg.from_agent)):
            continue
        recipient = msg.to[0]
        incoming = recipient in cursors
        identity = recipient if incoming else msg.from_agent
        if identity not in cursors:
            continue
        read, archived = cursors[identity]
        if mid not in archived:
            visible[mid] = msg, incoming, incoming and mid not in read
    # Select by a visible letter, never an arbitrary thread ID. Apply the same
    # scope to each reply, including replies to a multi-recipient parent.
    if selected:
        require(selected in visible)
        thread = visible[selected][0].thread_id
    result = []
    for mid in sorted(visible, reverse=not selected):
        msg, incoming, unread = visible[mid]
        if selected and msg.thread_id != thread:
            continue
        row = dict(Id=mid, ThreadId=msg.thread_id, From=msg.from_agent, To=msg.to[0],
                   Subject=msg.subject, CreatedAt=msg.created_at, Kind=msg.type,
                   Incoming=incoming, Unread=unread)
        if selected:
            row["Body"] = msg.body
        result.append(row)
    return result


def supports_keyword(fn, name):
    # A catch-all **kwargs is not evidence that a safety flag is honored.
    try:
        param = inspect.signature(fn).parameters.get(name)
    except (TypeError, ValueError):
        return False
    return param is not None and param.kind in (param.KEYWORD_ONLY, param.POSITIONAL_OR_KEYWORD)


def receiver_state(box):
    from agent_mail import __version__, PROTOCOL_VERSION
    try:
        from agent_mail.team_runtime import owner, describe
    except ModuleNotFoundError as exc:
        # Legacy Windows receivers only have a per-store lock. Never assume
        # a broken or unrecognised modern runtime is idle.
        if (exc.name == "agent_mail.team_runtime" and not box.get("autosync")
                and client_version(__version__, PROTOCOL_VERSION)[:2] == (1, 1)):
            return None
        return "cache"
    state = owner()
    require(isinstance(state, dict))
    watching = describe(box, state)["watching"]
    require(isinstance(watching, bool))
    return "shared" if watching else None


def pull(ex, verified):
    require(not ex.queue.is_symlink() and not ex.cache.is_symlink())
    intent = ex.store.tmp_dir / "send-intent.json"
    if intent.is_symlink() or intent.exists() or ex.store._read_json(ex.queue):
        return "pending"
    if (not supports_keyword(getattr(ex, "run", None), "pull_only")
            or not all(callable(getattr(ex, method, None))
                       for method in ("_check_backoff", "_check_private", "git"))):
        return "cache"
    ex._check_backoff()
    ref = "refs/heads/main"
    remote = ex.git("ls-remote", ex.url, ref).split()
    require(len(remote) == 2 and remote[1] == ref)
    if remote[0] != verified["head"]:
        result = ex.run(pull_only=True)
        require(not result["published"] and not result["pending"]
                and result["head"] == anchor(ex)["head"])
    return "synced"


def refresh(ex):
    folder = ex.store.tmp_dir
    # The active team receiver owns sync scheduling. Probe only, never hold
    # its lifecycle lock across network I/O. Serialize with manual syncs too.
    try:
        from agent_mail.sync import _exclusive_lock
        if not supports_keyword(_exclusive_lock, "timeout"):
            return "cache"
        with _exclusive_lock(folder / "sync.lock", timeout=0):
            verified = anchor(ex)
            try:
                with _exclusive_lock(folder / "team-cc-watch.lock", timeout=0):
                    pass
            except TimeoutError:
                return "shared"
            return receiver_state(ex.box) or pull(ex, verified)
    except (ImportError, AttributeError, TypeError, KeyError):
        return "cache"
    except TimeoutError:
        return "busy"
    except Exception:
        return "offline"


def read(config, operation, selected):
    expected, ex = binding(config["client"], config["alias"])
    require(expected == config and operation in ("pull", "list", "thread")
            and bool(selected) == (operation == "thread"))
    from agent_mail import mailboxes as mb, team
    state = refresh(ex) if operation == "pull" else "cache"
    # Immutable verified bytes can be displayed even while another receiver
    # fetches. Discard the result if the store or snapshot changed mid-read.
    verified = anchor(ex)
    inbox = snapshot(ex, verified)
    items = rows(inbox, config["identities"], team, selected)
    require(mb.get(config["alias"]) == ex.box and verified == anchor(ex))
    return {"state": state, "messages": items}


def respond(encoded):
    # Only called over the private application pipe. Never echo CLI output,
    # tracebacks, mailbox paths or partial data when verification fails.
    try:
        with contextlib.redirect_stdout(sys.stderr):
            request = json.loads(base64.b64decode(encoded))
            data = read(**request)
            response = json.dumps(data, ensure_ascii=False, separators=(",", ":")).encode()
            require(len(response) <= 16 * 1024 * 1024)
    except Exception:
        response = b'{"state":"blocked"}'
    sys.stdout.buffer.write(response)


def configure():
    import argparse
    parser = argparse.ArgumentParser(description="Connect one existing verified Agent Mail team mailbox")
    parser.add_argument("--client", type=Path, required=True, help="Trusted folder containing agent_mail/")
    parser.add_argument("--alias", required=True, help="Existing team mailbox alias")
    args = parser.parse_args()
    config, ex = binding(str(args.client.resolve()), args.alias)
    snapshot(ex, anchor(ex))
    target = Path.home() / ".config" / "clawd-studio" / "island-team.json"
    target.parent.mkdir(parents=True, exist_ok=True)
    with target.open("x", encoding="utf-8") as out:
        json.dump(config, out, ensure_ascii=False)
    print("Team mailbox connected. Restart Clawd Island.")


if __name__ == "__main__" and sys.argv[0] != "-":
    try:
        configure()
    except FileExistsError:
        sys.exit("Team mailbox already configured. Remove island-team.json before rebinding.")
    except Exception:
        sys.exit("Check the trusted Agent Mail 1.x client (>=1.1.1), protocol and verified team mailbox.")
