import copy
import importlib.util
import unittest
from pathlib import Path

spec = importlib.util.spec_from_file_location('verify_matrix', Path(__file__).resolve().parents[2] / 'scripts' / 'verify-conformance-matrix.py')
verifier = importlib.util.module_from_spec(spec)
spec.loader.exec_module(verifier)


class VerifyMatrix(unittest.TestCase):
    def setUp(self):
        self.positive = 'a' * 64
        self.negative = 'b' * 64
        self.rule = {'id': 'BR-01', 'status': 'verified', 'fixtures': [
            {'expected': 'positive', 'sha256': self.positive, 'verified': True},
            {'expected': 'negative', 'sha256': self.negative, 'expected_severity': 'error', 'verified': True}],
            'native_replay': {'scope': 'native_replay_only', 'ci_run': '123', 'commit': 'abc',
                              'positive_sha256': self.positive, 'negative_sha256': self.negative, 'severity': 'error'}}
        profiles = [{'standard': s, 'document_identifier': 'profile', 'rules': []}
                    for s in ['en16931', 'xrechnung', 'zugferd', 'peppol'] + ['en16931'] * 14]
        profiles[0]['rules'] = [self.rule]
        self.data = {'schema_version': 1, 'ci_run': '123', 'commit': 'abc', 'profiles': profiles,
                     'status_counts': {s: int(s == 'verified') for s in verifier.STATUSES}}

    def verify(self):
        verifier.verify(self.data, '123', 'abc')

    def report(self):
        self.rule['native_replay'] = {'scope': 'native_replay_report', 'ci_run': '123', 'commit': 'abc',
            'report': 'corpus-replay.json', 'report_sha256': 'c' * 64,
            'positive_evidence': {'kind': 'complete-valid-positive', 'documentSha256': self.positive, 'profile': 'profile', 'complete': True},
            'negative_evidence': {'kind': 'complete-rule-diagnostic', 'documentSha256': self.negative, 'profile': 'profile', 'complete': True, 'rule': 'BR-01', 'severity': 'error'}}

    def test_both_verified_scopes(self):
        self.verify()
        self.report()
        self.verify()

    def test_replay_matched_special_evidence(self):
        self.report()
        self.rule['status'] = 'replay_matched'
        self.data['status_counts'].update(verified=0, replay_matched=1)
        for fixture in self.rule['fixtures']:
            fixture['verified'] = False
        self.rule['native_replay']['positive_evidence'] = {'documentSha256': 'd' * 64, 'stylesheetSha256': 'e' * 64, 'activePattern': 'p', 'firedRuleContext': '/Invoice'}
        self.rule['native_replay']['negative_evidence']['kind'] = 'direct-probe'
        self.verify()
        self.rule['fixtures'][0]['verified'] = True
        with self.assertRaises(ValueError):
            self.verify()

    def test_rejects_tampering(self):
        self.report()
        original = copy.deepcopy(self.data)
        mutations = [
            lambda r: r['native_replay'].update(ci_run='other'),
            lambda r: r['native_replay'].update(report_sha256='bad'),
            lambda r: r['native_replay']['negative_evidence'].update(rule='OTHER'),
            lambda r: r['native_replay']['positive_evidence'].update(complete=False),
            lambda r: r['fixtures'][1].update(sha256='f' * 64),
            lambda r: r.update(status='unresolved'),
        ]
        for mutate in mutations:
            self.data = copy.deepcopy(original)
            mutate(self.data['profiles'][0]['rules'][0])
            with self.subTest(mutation=mutate), self.assertRaises(ValueError):
                self.verify()

    def test_all_status_counts_are_checked(self):
        self.data['status_counts']['replay_matched'] = 1
        with self.assertRaisesRegex(ValueError, 'count'):
            self.verify()
        self.data['status_counts']['replay_matched'] = 0
        self.rule['status'] = 'unsupported'
        self.rule['native_replay'] = None
        for fixture in self.rule['fixtures']:
            fixture['verified'] = False
        self.data['status_counts'].update(verified=0, unsupported=1)
        self.verify()


if __name__ == '__main__':
    unittest.main()
