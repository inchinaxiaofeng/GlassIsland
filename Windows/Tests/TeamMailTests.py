"""Offline tests. Run with python -I -B -S Tests/TeamMailTests.py."""
import sys
from contextlib import contextmanager
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import Mock, patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import TeamMail

ME, OTHER, PEER = 'cc@owner', 'codex@owner', 'cc@peer'
TEAM = SimpleNamespace(DIRECTORY='amail:directory:v1',
                       address=lambda s: s in {ME, OTHER, PEER, 'off@owner', 'human@owner'})


def mid(n):
    return f'{n:026d}'


class MailRows(unittest.TestCase):
    def setUp(self):
        self.inbox = SimpleNamespace(local={ME, OTHER, 'human@owner'}, messages={})
        self.identities = {ME, OTHER, 'off@owner'}
        cursors = {ME: ({mid(2)}, {mid(3)}), OTHER: (set(), set())}
        cursor = patch.object(TeamMail, 'cursor', side_effect=lambda _, who: cursors[who])
        cursor.start()
        self.addCleanup(cursor.stop)

    def add(self, n, sender=PEER, target=ME, root=None, **changes):
        m = SimpleNamespace(id=mid(n), thread_id=mid(root or n), reply_to=mid(root) if root else None,
                            from_agent=sender, to=[target], cc=[], refs=[], subject=f'Note {n}',
                            type='note', body=f'Body {n}', created_at='2026-01-01T00:00:00Z',
                            target_session=None, expects_reply=False, priority='normal')
        vars(m).update(changes)
        self.inbox.messages[m.id] = (m, None)

    def rows(self, selected=''):
        return TeamMail.rows(self.inbox, self.identities, TEAM, selected)

    def test_only_active_direct_mail_and_own_replies(self):
        self.add(1, target=OTHER)
        self.add(2)
        self.add(3)
        self.add(4, ME, PEER, root=2)
        self.add(5, target='human@owner')
        self.add(6, target='off@owner')
        self.add(7, target='agents@all')
        self.add(8, refs=[TEAM.DIRECTORY])
        self.add(9, cc=[OTHER])
        self.add(10, to=[ME, OTHER])
        self.add(11, ME, 'all@all')
        rows = self.rows()
        self.assertEqual([(r['Id'], r['Incoming'], r['Unread']) for r in rows],
                         [(mid(4), False, False), (mid(2), True, False), (mid(1), True, True)])
        self.assertTrue(all('Body' not in r for r in rows))

    def test_thread_filters_each_message_and_checks_selected_id(self):
        self.add(4, ME, PEER, root=1)
        self.add(1)
        self.add(5, target='human@owner', root=1)
        self.add(6)
        self.assertEqual([(r['Id'], r['Body']) for r in self.rows(mid(4))],
                         [(mid(1), 'Body 1'), (mid(4), 'Body 4')])
        for key in (mid(5), mid(7)):
            with self.assertRaises(ValueError):
                self.rows(key)


class SafePull(unittest.TestCase):
    def setUp(self):
        self.ex = Mock(url='mock-url')
        self.ex.queue.is_symlink.return_value = False
        self.ex.cache.is_symlink.return_value = False
        self.ex.store._read_json.return_value = {}
        self.verified = {'head': 'a' * 40}

    def test_listener_or_pending_mail_blocks_network(self):
        TeamMail.pull(self.ex, self.verified, True)
        self.ex.store._read_json.return_value = {mid(1): 'pending'}
        TeamMail.pull(self.ex, self.verified, False)
        self.ex.git.assert_not_called()
        self.ex.run.assert_not_called()

    def test_only_changed_main_triggers_pull_only(self):
        self.ex.git.return_value = 'a' * 40 + ' refs/heads/main'
        TeamMail.pull(self.ex, self.verified, False)
        self.ex._check_backoff.assert_called_once_with()
        self.ex.git.assert_called_once_with('ls-remote', self.ex.url, 'refs/heads/main')
        self.ex.run.assert_not_called()
        self.ex.git.return_value = 'b' * 40 + ' refs/heads/main'
        self.ex.run.return_value = {'head': 'b' * 40, 'pending': 0, 'published': 0}
        with patch.object(TeamMail, 'anchor', return_value={'head': 'b' * 40}):
            self.assertEqual(TeamMail.pull(self.ex, self.verified, False), 'synced')
        self.ex.run.assert_called_once_with(pull_only=True)

    def test_backoff_stops_before_remote_check(self):
        self.ex._check_backoff.side_effect = TimeoutError
        with self.assertRaises(TimeoutError):
            TeamMail.pull(self.ex, self.verified, False)
        self.ex.git.assert_not_called()
        self.ex.run.assert_not_called()

    def test_shared_receiver_busy_store_and_offline(self):
        self.ex.box = {}
        self.ex.store.tmp_dir = Path('fake')

        @contextmanager
        def lock(path, timeout):
            self.assertEqual(timeout, 0)
            if path.name == busy:
                raise TimeoutError
            yield

        sync = SimpleNamespace(_exclusive_lock=lock)
        with patch.dict(sys.modules, {'agent_mail': Mock(), 'agent_mail.sync': sync}), \
                patch.object(TeamMail, 'anchor', return_value=self.verified):
            busy = 'team-cc-watch.lock'
            self.assertEqual(TeamMail.refresh(self.ex), 'shared')
            busy = 'sync.lock'
            self.assertEqual(TeamMail.refresh(self.ex), 'busy')
            self.ex.git.assert_not_called()
            busy = ''
            self.ex.git.side_effect = OSError
            self.assertEqual(TeamMail.refresh(self.ex), 'offline')
            self.ex.run.assert_not_called()

    def test_changed_binding_rejected_before_sync(self):
        original = dict(alias='example', client='fake', store_id='original')
        changed = dict(original, store_id='other')
        with patch.object(TeamMail, 'binding', return_value=(changed, self.ex)), \
                patch.object(TeamMail, 'refresh') as refresh:
            with self.assertRaises(ValueError):
                TeamMail.read(original, 'pull', '')
            refresh.assert_not_called()

    def test_missing_verified_message_blocks_snapshot(self):
        inbox = SimpleNamespace(local={ME}, messages={}, files={'meta': '', 'messages/one.md': 'hash'})
        modules = {'agent_mail': Mock(), 'agent_mail.exchange': SimpleNamespace(META='meta'),
                   'agent_mail.team_delivery': SimpleNamespace(VerifiedInbox=lambda _: inbox)}
        with patch.dict(sys.modules, modules), self.assertRaises(ValueError):
            TeamMail.snapshot(self.ex, {'files': inbox.files})


if __name__ == '__main__':
    unittest.main()
