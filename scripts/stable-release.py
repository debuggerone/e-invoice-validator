"""Bind a stable publication to a maintainer decision on the exact validation run."""
import json
import os
import subprocess
from urllib.parse import urlparse


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def validate(env, get):
    version = env["RELEASE_VERSION"]
    if "-" in version or int(version.split(".")[0]) == 0:
        return
    require(env["RELEASE_MODE"] in ("author-signature", "github-attestation", "docker"), "Unknown signing mode")
    scope = "docker" if env["RELEASE_MODE"] == "docker" else "packages"
    for number in (111, 126):
        issue = get(f"issues/{number}")
        require(issue["state"] == "closed" and issue["state_reason"] == "completed",
                f"Stable release requires completed issue #{number}")
    approval = env.get("STABLE_APPROVAL_COMMENT", "")
    require(approval.isdecimal(), "Missing release environment approval comment ID")
    comment = get(f"issues/comments/{approval}")
    require(comment["issue_url"].endswith("/issues/126") and comment["user"]["login"] == "debuggerone",
            "Expected a maintainer decision on #126")
    decision = json.loads(comment["body"])
    require(decision["version"] == version and decision["commit"] == env["GITHUB_SHA"]
            and str(decision["run"]) == env["RELEASE_RUN"] and decision[scope] is True,
            "Approval does not match the release")
    if scope == "packages":
        require(decision.get("signing", "author-signature") == env["RELEASE_MODE"],
                "Signing method differs from the maintainer decision")
        if version.startswith("1.0."):
            require(decision.get("lts") == "1.0.x" and decision.get("term_months") == 60,
                    "The 1.0.x line requires explicit 60-month LTS approval")
    for key in ("matrix", "capacity", "integrity"):
        link = urlparse(decision[key])
        require(link.scheme == "https" and link.hostname, f"Missing {key} evidence")
    require(isinstance(decision["exceptions"], list), "Explicit exception register required")
    for exception in decision["exceptions"]:
        require(all(exception[k].strip() for k in ("scope", "risk", "reason", "approver")),
                "Incomplete exception")


def github(path):
    endpoint = f"repos/{os.environ['GITHUB_REPOSITORY']}/{path}"
    return json.loads(subprocess.check_output(["gh", "api", endpoint]))


if __name__ == "__main__":
    validate(os.environ, github)
