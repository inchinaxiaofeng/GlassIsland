"""Offline tests. Run with python -I -B -S Tests/TeamMailTests.py."""
import re
import sys
from contextlib import contextmanager
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import Mock, create_autospec, patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import TeamMail

ME, OTHER, PEER = 'cc@owner', 'codex@owner', 'cc@peer'
TEAM = SimpleNamespace(DIRECTORY='amail:directory:v1',
                       address=lambda s: s in {ME, OTHER, PEER, 'off@owner', 'human@owner'})


def mid(n):
    return f'{n:026d}'


class Compatibility(unittest.TestCase):
    def test_version_and_protocol_boundaries(self):
        for version in ('1.1.1', '1.7.6', '1.8.0', '1.10.2'):
            self.assertEqual(TeamMail.client_version(version, '0.1')[0], 1)
        for version in ('1.1.0', '1.8.0-rc1', '1.8', '2.0.0', None):
            with self.assertRaises(ValueError):
                TeamMail.client_version(version, '0.1')
        with self.assertRaises(ValueError):
            TeamMail.client_version('1.8.0', '0.2')

    def test_old_client_without_runtime_and_modern_missing_dependency(self):
        package = SimpleNamespace(__version__='1.1.1', PROTOCOL_VERSION='0.1')
        with patch.dict(sys.modules, {'agent_mail': package, 'agent_mail.team_runtime': None}):
            self.assertIsNone(TeamMail.receiver_state({'autosync': False}))
            self.assertEqual(TeamMail.receiver_state({'autosync': True}), 'cache')
            package.__version__ = '1.8.0'
            self.assertEqual(TeamMail.receiver_state({'autosync': False}), 'cache')

    def test_cursor_merges_read_ack_archive_only_for_expected_identity(self):
        store = Mock()
        store._cursor_token.return_value = 'local'
        node_a, node_b = Mock(), Mock()
        node_a.is_symlink.return_value = node_b.is_symlink.return_value = False
        store.cursors_dir.glob.return_value = [node_a, node_b]
        states = {node_a: dict(agent_id=ME, read_ids=[mid(1)], acked_ids=[], archived_ids=[]),
                  node_b: dict(agent_id=ME, read_ids=[], acked_ids=[mid(2)], archived_ids=[mid(3)])}
        store._read_json.side_effect = states.__getitem__
        mb = SimpleNamespace(ID=re.compile('[0-9A-Z]{26}'))
        with patch.dict(sys.modules, {'agent_mail': SimpleNamespace(mailboxes=mb)}):
            self.assertEqual(TeamMail.cursor(store, ME), ({mid(1), mid(2)}, {mid(3)}))
            states[node_b]['agent_id'] = OTHER
            with self.assertRaises(ValueError):
                TeamMail.cursor(store, ME)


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
        self.add(12, target='#design')
        self.add(13, target='all@owner')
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
        self.ex.box = {'alias': 'sample', 'autosync': True, 'enabled': True}
        self.ex.run = create_autospec(lambda pull_only=False: None)
        self.ex.store.tmp_dir = Path('fake')
        for name in ('exists', 'is_symlink'):
            guard = patch.object(Path, name, return_value=False)
            guard.start()
            self.addCleanup(guard.stop)
        self.ex.queue.is_symlink.return_value = False
        self.ex.cache.is_symlink.return_value = False
        self.ex.store._read_json.return_value = {}
        self.verified = {'head': 'a' * 40}
        self.ex.git.return_value = 'a' * 40 + ' refs/heads/main'

    def test_pending_mail_or_send_intent_blocks_network(self):
        with patch.object(Path, 'exists', lambda path: path.name == 'send-intent.json'):
            self.assertEqual(TeamMail.pull(self.ex, self.verified), 'pending')
        self.ex.store._read_json.return_value = {mid(1): 'pending'}
        self.assertEqual(TeamMail.pull(self.ex, self.verified), 'pending')
        self.ex.git.assert_not_called()
        self.ex.run.assert_not_called()

    def test_missing_or_ambiguous_pull_only_interface_never_probes_remote(self):
        for fn in (None, lambda: None, lambda **kwargs: None):
            self.ex.run = fn
            self.assertEqual(TeamMail.pull(self.ex, self.verified), 'cache')
        self.ex.git.assert_not_called()

    def test_only_changed_main_triggers_pull_only(self):
        TeamMail.pull(self.ex, self.verified)
        self.ex._check_backoff.assert_called_once_with()
        self.ex.git.assert_called_once_with('ls-remote', self.ex.url, 'refs/heads/main')
        self.ex.run.assert_not_called()
        self.ex.git.return_value = 'b' * 40 + ' refs/heads/main'
        self.ex.run.return_value = {'head': 'b' * 40, 'pending': 0, 'published': 0}
        with patch.object(TeamMail, 'anchor', return_value={'head': 'b' * 40}):
            self.assertEqual(TeamMail.pull(self.ex, self.verified), 'synced')
        self.ex.run.assert_called_once_with(pull_only=True)

    def test_backoff_stops_before_remote_check(self):
        self.ex._check_backoff.side_effect = TimeoutError
        with self.assertRaises(TimeoutError):
            TeamMail.pull(self.ex, self.verified)
        self.ex.git.assert_not_called()
        self.ex.run.assert_not_called()

    @contextmanager
    def runtime(self):
        self.busy = ''
        @contextmanager
        def lock(path, timeout):
            self.assertEqual(timeout, 0)
            if path.name == self.busy:
                raise TimeoutError
            yield

        package = SimpleNamespace(__version__='1.8.0', PROTOCOL_VERSION='0.1')
        sync = SimpleNamespace(_exclusive_lock=lock)
        runtime = Mock()
        runtime.owner.return_value = {}
        runtime.describe.return_value = {'watching': False}
        with patch.dict(sys.modules, {'agent_mail': package, 'agent_mail.sync': sync,
                                      'agent_mail.team_runtime': runtime}), \
                patch.object(TeamMail, 'anchor', return_value=self.verified):
            yield runtime

    def test_shared_receiver_busy_store_and_offline(self):
        with self.runtime():
            self.busy = 'team-cc-watch.lock'
            self.assertEqual(TeamMail.refresh(self.ex), 'shared')
            self.busy = 'sync.lock'
            self.assertEqual(TeamMail.refresh(self.ex), 'busy')
            self.ex.git.assert_not_called()
            self.busy = ''
            self.ex.git.side_effect = OSError
            self.assertEqual(TeamMail.refresh(self.ex), 'offline')
            self.ex.run.assert_not_called()

    def test_auto_and_manual_owner_only_share_monitored_mailbox(self):
        with self.runtime() as runtime:
            for auto in (True, False):
                state = {'auto': auto, 'only': ['sample']}
                runtime.owner.return_value = state
                runtime.describe.return_value = {'watching': True}
                self.assertEqual(TeamMail.refresh(self.ex), 'shared')
                runtime.describe.assert_called_with(self.ex.box, state)
            self.ex.git.assert_not_called()
            runtime.describe.return_value = {'watching': False}
            for state in ({}, {'auto': True, 'only': ['elsewhere']}):
                runtime.owner.return_value = state
                self.assertEqual(TeamMail.refresh(self.ex), 'synced')
                runtime.describe.assert_called_with(self.ex.box, state)
            self.assertEqual(self.ex.git.call_count, 2)

    def test_missing_lock_or_runtime_dependency_preserves_verified_cache(self):
        with self.runtime() as runtime:
            runtime.owner.side_effect = ModuleNotFoundError('win32api')
            self.assertEqual(TeamMail.refresh(self.ex), 'cache')
            runtime.owner.reset_mock()
            del sys.modules['agent_mail.sync']._exclusive_lock
            self.assertEqual(TeamMail.refresh(self.ex), 'cache')
            runtime.owner.assert_not_called()
            self.ex.git.assert_not_called()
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
