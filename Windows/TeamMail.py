"""Read pinned Agent Mail team mailboxes. Embedded in Clawd Island for Windows."""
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


def _box_config_and_exchange(root, box, mb, team, Exchange):
    require(team.address(box.get("me", "")) and box.get("alias")
            and not any(box.get(k) for k in ("joining", "mounting", "session")))
    observe = bool(box.get("observe", False))
    owner = box["me"].split("@")[1]
    identities = sorted(set(mb.senders(box)))
    if not identities and observe:
        identities = [box["me"]]
    require(identities and all(team.address(a) and a.split("@")[1] == owner for a in identities))
    store = mb.open_box(box)
    meta = store._read_json(store.meta_path)
    require(meta.get("external") is True and meta.get("addressing") in team.MODES
            and meta["addressing"] in ("github-agent-v1", "github-agent-v2")
            and meta.get("store_id") == box["store_id"]
            and meta.get("repository_id") == box["repository_id"])
    config = {key: box[key] for key in ("alias", "repository", "repository_id", "store_id", "me")}
    config.update(client=str(root), python=sys.executable, identities=identities, observe=observe)
    return config, Exchange(box, store)


def binding(client, alias):
    # No PATH discovery, ambient site-packages, automatic mounting or enrollment.
    root = Path(client)
    require(root.is_absolute() and root.drive.endswith(":") and root.resolve() == root
            and (root / "agent_mail" / "__init__.py").is_file())
    if str(root) not in sys.path:
        sys.path.insert(0, str(root))
    from agent_mail import __version__, PROTOCOL_VERSION, mailboxes as mb, team
    from agent_mail.exchange import Exchange
    from agent_mail.team_delivery import VerifiedInbox
    client_version(__version__, PROTOCOL_VERSION)
    require(team.DIRECTORY == "amail:directory:v1"
            and callable(getattr(team, "verify_messages", None))
            and callable(getattr(VerifiedInbox, "_verified_blob", None)))
    box = mb.get(alias)
    require(box.get("alias") == alias)
    return _box_config_and_exchange(root, box, mb, team, Exchange)


def _norm_config(cfg):
    norm = dict(cfg)
    norm.setdefault("observe", False)
    return norm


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
    require(inbox.files == verified["files"] and (inbox.local or ex.box.get("observe"))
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


def group_members(inbox, team):
    groups = {}

    def add_group(name, members):
        if not isinstance(name, str) or not name:
            return
        key = name if name.startswith("#") else "#" + name
        bucket = groups.setdefault(key.lower(), set())
        if isinstance(members, (list, set, tuple)):
            for m in members:
                if isinstance(m, str) and m:
                    bucket.add(m)

    raw_groups = getattr(inbox, "groups", None)
    if isinstance(raw_groups, dict):
        for gname, members in raw_groups.items():
            add_group(gname, members)

    raw_dir = getattr(inbox, "directory", None)
    if isinstance(raw_dir, dict) and isinstance(raw_dir.get("groups"), dict):
        for gname, members in raw_dir["groups"].items():
            add_group(gname, members)

    for _, (msg, _) in getattr(inbox, "messages", {}).items():
        refs = getattr(msg, "refs", None) or []
        if team.DIRECTORY not in refs:
            continue
        body = getattr(msg, "body", "") or ""
        if not body.strip().startswith("{"):
            continue
        try:
            payload = json.loads(body)
        except Exception:
            continue
        if isinstance(payload, dict) and isinstance(payload.get("groups"), dict):
            for gname, members in payload["groups"].items():
                add_group(gname, members)

    return groups


def matches_identity(recipient, identity, groups):
    if not isinstance(recipient, str) or not recipient:
        return False
    if recipient == identity:
        return True
    if "@" not in identity:
        return False
    agent_name, owner = identity.split("@", 1)
    if recipient == "all@all":
        return True
    if recipient == "human@all":
        return agent_name == "human"
    if recipient == "agents@all":
        return agent_name != "human"
    if recipient == "all@" + owner:
        return True
    if recipient.startswith("#"):
        return identity in groups.get(recipient.lower(), ())
    return False


def rows(inbox, identities, team, selected="", store_id="", alias="", identity_me="", observe=False):
    local_set = inbox.local.intersection(identities) if getattr(inbox, "local", None) else set()
    if not local_set and observe and identities:
        local_set = set(identities)
    cursors = {}
    for a in local_set:
        if observe and (not getattr(inbox, "cursors_dir", None) or not inbox.cursors_dir.is_dir()):
            cursors[a] = (set(), set())
        else:
            cursors[a] = cursor(inbox, a)
    require(cursors)
    groups = group_members(inbox, team)
    visible = {}
    for mid, (msg, _) in inbox.messages.items():
        refs = getattr(msg, "refs", None) or []
        if team.DIRECTORY in refs or not team.address(msg.from_agent):
            continue
        to_list = [r for r in (getattr(msg, "to", None) or []) if isinstance(r, str) and r]
        cc_list = [r for r in (getattr(msg, "cc", None) or []) if isinstance(r, str) and r]
        all_recipients = to_list + cc_list
        matched = [a for a in cursors if any(matches_identity(r, a, groups) for r in all_recipients)]
        incoming_targets = [a for a in matched if a != msg.from_agent or a in to_list]
        is_sender = msg.from_agent in cursors
        if not incoming_targets and not is_sender:
            continue
        if incoming_targets:
            if all(mid in cursors[a][1] for a in incoming_targets):
                continue
            incoming = True
            unread = any(mid not in cursors[a][0] and mid not in cursors[a][1] for a in incoming_targets)
        else:
            if mid in cursors[msg.from_agent][1]:
                continue
            incoming = False
            unread = False
        # Keyed strictly by mid within this store so multi-recipient/CC matches
        # are deduplicated to at most one entry.
        visible[mid] = msg, incoming, unread
    # Select by a visible letter, never an arbitrary thread ID.
    if selected:
        require(selected in visible)
        thread = visible[selected][0].thread_id
    result = []
    for mid in sorted(visible, reverse=not selected):
        msg, incoming, unread = visible[mid]
        if selected and msg.thread_id != thread:
            continue
        to_str = ", ".join(r for r in (getattr(msg, "to", None) or []) if isinstance(r, str))
        row = dict(Id=mid, ThreadId=msg.thread_id, From=msg.from_agent, To=to_str,
                   Subject=msg.subject, CreatedAt=msg.created_at, Kind=msg.type,
                   Incoming=incoming, Unread=unread)
        cc_list = [r for r in (getattr(msg, "cc", None) or []) if isinstance(r, str) and r]
        if cc_list:
            row["Cc"] = ", ".join(cc_list)
        reply_to = getattr(msg, "reply_to", None)
        if reply_to:
            row["ReplyTo"] = reply_to
        if store_id:
            row["StoreId"] = store_id
        if alias:
            row["Alias"] = alias
        if identity_me:
            row["Identity"] = identity_me
        if selected:
            row["Body"] = msg.body
        result.append(row)
    return result


def dedup_unread_count(mailboxes_data):
    seen = set()
    for entry in mailboxes_data:
        sid = entry.get("store_id") or ""
        for row in entry.get("messages") or []:
            if row.get("Incoming") and row.get("Unread"):
                seen.add((sid, row["Id"]))
    return len(seen)


def discover_enabled_aliases(mailboxes_path=None):
    path = Path(mailboxes_path) if mailboxes_path else (Path.home() / ".config" / "agent-mail" / "mailboxes.json")
    try:
        if not path.is_file() or path.is_symlink() or path.stat().st_size > 256 * 1024:
            return []
        raw = json.loads(path.read_text(encoding="utf-8"))
    except Exception:
        return []
    entries = []
    if isinstance(raw, list):
        entries = raw
    elif isinstance(raw, dict):
        if isinstance(raw.get("mailboxes"), list):
            entries = raw["mailboxes"]
        elif isinstance(raw.get("mailboxes"), dict):
            entries = list(raw["mailboxes"].values())
        else:
            entries = [v for v in raw.values() if isinstance(v, dict)]
    aliases = []
    seen = set()
    for box in entries:
        if not isinstance(box, dict):
            continue
        if box.get("enabled", True) is False:
            continue
        if any(box.get(k) for k in ("joining", "mounting", "session")):
            continue
        alias = box.get("alias")
        if isinstance(alias, str) and alias and alias not in seen:
            seen.add(alias)
            aliases.append(alias)
    return aliases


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


def _read_one(box_cfg, ex, operation, selected, mb, team):
    state = refresh(ex) if operation == "pull" else "cache"
    # Immutable verified bytes can be displayed even while another receiver
    # fetches. Discard the result if the store or snapshot changed mid-read.
    verified = anchor(ex)
    inbox = snapshot(ex, verified)
    items = rows(inbox, box_cfg["identities"], team, selected=selected,
                 store_id=box_cfg.get("store_id", ""), alias=box_cfg.get("alias", ""),
                 identity_me=box_cfg.get("me", ""), observe=bool(box_cfg.get("observe", False)))
    require(mb.get(box_cfg["alias"]) == ex.box and verified == anchor(ex))
    unread = len({(box_cfg.get("store_id", ""), r["Id"]) for r in items if r["Incoming"] and r["Unread"]})
    return {
        "alias": box_cfg.get("alias", ""),
        "store_id": box_cfg.get("store_id", ""),
        "identity": box_cfg.get("me", ""),
        "observe": bool(box_cfg.get("observe", False)),
        "state": state,
        "unread_count": unread,
        "messages": items,
    }


def read(config, operation, selected, target_store_id="", all_mailboxes=False, mailboxes_path=None):
    expected, ex = binding(config["client"], config["alias"])
    require(_norm_config(expected) == _norm_config(config) and operation in ("pull", "list", "thread")
            and bool(selected) == (operation == "thread"))
    from agent_mail import mailboxes as mb, team
    if not all_mailboxes:
        entry = _read_one(expected, ex, operation, selected, mb, team)
        return {
            "state": entry["state"],
            "alias": entry["alias"],
            "store_id": entry["store_id"],
            "identity": entry["identity"],
            "observe": entry["observe"],
            "unread_count": entry["unread_count"],
            "mailboxes": [entry],
            "messages": entry["messages"],
        }

    aliases = discover_enabled_aliases(mailboxes_path)
    if expected["alias"] not in aliases:
        aliases.insert(0, expected["alias"])

    if operation == "thread":
        chosen_cfg, chosen_ex = expected, ex
        if target_store_id and target_store_id != expected["store_id"]:
            matched = False
            for alias in aliases:
                if alias == expected["alias"]:
                    continue
                try:
                    c, e = binding(config["client"], alias)
                except Exception:
                    continue
                if c.get("store_id") == target_store_id:
                    chosen_cfg, chosen_ex = c, e
                    matched = True
                    break
            require(matched)
        entry = _read_one(chosen_cfg, chosen_ex, operation, selected, mb, team)
        return {
            "state": entry["state"],
            "alias": entry["alias"],
            "store_id": entry["store_id"],
            "identity": entry["identity"],
            "observe": entry["observe"],
            "unread_count": entry["unread_count"],
            "mailboxes": [entry],
            "messages": entry["messages"],
        }

    entries = []
    seen_stores = set()
    for alias in aliases:
        try:
            if alias == expected["alias"]:
                c, e = expected, ex
            else:
                c, e = binding(config["client"], alias)
            sid = c.get("store_id", "")
            if sid and sid in seen_stores:
                continue
            entry = _read_one(c, e, operation, "", mb, team)
            if sid:
                seen_stores.add(sid)
            entries.append(entry)
        except Exception:
            if alias == expected["alias"]:
                raise
            continue
    require(entries)
    primary = entries[0]
    total_unread = dedup_unread_count(entries)
    return {
        "state": primary["state"],
        "alias": primary["alias"],
        "store_id": primary["store_id"],
        "identity": primary["identity"],
        "observe": primary["observe"],
        "unread_count": total_unread,
        "mailboxes": entries,
        "messages": primary["messages"],
    }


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
