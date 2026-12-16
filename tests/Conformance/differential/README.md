# Differential regression inputs

The KoSIT comparator automatically reduces the first reproducible disagreement in a run. It preserves the scenario, decision, validation stages, rule counts, effective severities and location deltas. The budget is 32 comparisons and 180 seconds. A timeout, unstable finding or engine error does not turn a failed comparison into a pass.

The reduction stays under the comparison output directory in `reductions/<original SHA-256>/`. The workflow deliberately excludes raw reductions from public artifacts. With the same already-built smoke runner, use `python3 scripts/replay_disagreement.py JAR CONFIG REPLAY_DIRECTORY` to reproduce the recorded mismatch. Use a copy of the input, never a production invoice in this directory.

After fixing a disagreement, add only a redistributable synthetic XML reproducer here. Its filename must be unique across the corpus. Every XML in this directory is automatically compared on future runs and must agree with the official reference. Keep private customer inputs and restricted upstream material outside Git.

Review the exact reduced bytes for publication rights and sensitive data. For an original synthetic case that you can redistribute, run the following after the fix with the same rule identities.

```sh
python3 scripts/promote_disagreement.py JAR CONFIG REPLAY_DIRECTORY \
  --reviewed-redistributable-synthetic-sha256 REVIEWED_DIGEST
```

Promotion requires two fresh matching comparisons. It writes one content-addressed XML and leaves the manifest, original and private reductions outside the repository. Never approve a digest solely because it appears in the replay manifest.
