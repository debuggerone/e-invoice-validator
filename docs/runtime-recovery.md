# Runtime ownership and recovery

| Boundary | Shared implementation | Recovery |
| --- | --- | --- |
| Direct and offline issuance | `CliOperation` owns input and output indexes and file versus batch classification. `CliOffline` verifies assets. `CliIsolation` supervises the process and promotes completed files. | For `cli-isolation`, correlate the stable operation name and exit status. Inspect the original input and destination before retrying. Use a fresh destination. |
| Rule installation | `RuleCache` uses `OfflineAssetInstaller` and `OfflineRuntime`. One exclusive writer updates a single lock file. | Keep the prior lock and archives. Retry a failed download with the same digest. Roll back to reverify the previous installation. Remove abandoned temporary files only after all writers exit. |
| Batch and repair | `CaptureValidation` binds both HTTP routes to the captured package and validator. | Retry missing batch IDs after a disconnect. Regenerate a repair plan if either digest changes. |
| Migration | `RulePortfolio` and `PortfolioReport` share one ordered comparison stream. | Use a private per-run directory. Restart from checkpoints using identical verified packages. Treat a missing summary as incomplete. |

Linux production workers retain configured process and cgroup bounds. Windows AppContainer checks remain separate. The Java adapter requires a dedicated local host. The independent Repair and KoSIT projects are packed twice in CI for both .NET targets and included in the release inventory from 1.2.0. The 1.0.x public API baseline remains unchanged.
