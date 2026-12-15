import json
from pathlib import Path
import runpy
import unittest

validate = runpy.run_path(str(Path(__file__).resolve().parents[2] / "scripts/stable-release.py"))["validate"]


class StableReleaseTests(unittest.TestCase):
    def setUp(self):
        self.env = dict(RELEASE_VERSION="1.0.0", GITHUB_SHA="abc", RELEASE_RUN="42",
                        RELEASE_MODE="author-signature", STABLE_APPROVAL_COMMENT="123")
        self.decision = dict(version="1.0.0", commit="abc", run=42, lts="1.0.x", term_months=60, packages=True, docker=False,
                             exceptions=[], **{k: "https://example.org/" + k for k in
                                               ("capacity", "matrix", "integrity")})

    def get(self, path):
        if path == "issues/comments/123":
            return dict(user=dict(login="debuggerone"), issue_url="https://api.github.com/repos/a/b/issues/126",
                        body=json.dumps(self.decision))
        return dict(state="closed", state_reason="completed")

    def test_exact_authorization(self):
        validate(self.env, self.get)
        for key, value in (("GITHUB_SHA", "other"), ("RELEASE_RUN", "43"), ("RELEASE_MODE", "docker"),
                           ("RELEASE_MODE", "github-attestation"), ("STABLE_APPROVAL_COMMENT", "")):
            with self.subTest(key=key, value=value), self.assertRaises(ValueError):
                validate({**self.env, key: value}, self.get)

    def test_signed_provenance_requires_matching_approval(self):
        self.decision["signing"] = "github-attestation"
        validate({**self.env, "RELEASE_MODE": "github-attestation"}, self.get)
        with self.assertRaises(ValueError):
            validate(self.env, self.get)

    def test_lts_term_must_be_explicit(self):
        del self.decision["term_months"]
        with self.assertRaises(ValueError):
            validate(self.env, self.get)

    def test_community_review_is_optional_for_both_channels(self):
        def get_required(path):
            self.assertNotEqual(path, "issues/103")
            return self.get(path)

        self.decision["docker"] = True
        for mode in ("author-signature", "docker"):
            with self.subTest(mode=mode):
                validate({**self.env, "RELEASE_MODE": mode}, get_required)

    def test_required_issues_must_be_completed(self):
        for number in (111, 126):
            for state in ("open", "closed"):
                with self.subTest(number=number, state=state), self.assertRaises(ValueError):
                    validate(self.env, lambda path: dict(state=state, state_reason="not_planned")
                             if path == f"issues/{number}" else self.get(path))

    def test_missing_evidence(self):
        for key in ("matrix", "capacity", "integrity"):
            with self.subTest(key=key), self.assertRaises(ValueError):
                self.decision[key] = ""
                try:
                    validate(self.env, self.get)
                finally:
                    self.decision[key] = "https://example.org/" + key

    def test_prereleases_need_no_stable_decision(self):
        for version in ("0.6.2", "1.0.0-rc.1"):
            validate(dict(RELEASE_VERSION=version), None)
