# OCI Capacity Watch

[中文](README.md) · [Windows guide](docs/QUICKSTART.md) · [Release notes](docs/RELEASE.md) · [Integrity checks](docs/PORTABLE.md) · [Public builds and Code signing policy](.github/ci/BUILD.md)

A bilingual Windows x64 desktop monitor for two OCI Flex shapes. Compare up to four sources, see when a check is inconclusive and receive alerts when capacity changes. Works with .NET Framework 4.8.

**v0.8.0 for Windows x64.** Use only an explicitly stable v0.8.0 portable build on the [original releases page](https://github.com/pangyi359-prog/oci-capacity-watch/releases). If only pre-releases are listed, wait. Files marked `unsigned-review` or `ON_HOLD` are for controlled reviews only. Stop if blocked. Keep Windows protections enabled. See the [illustrated offline guide](docs/LOCAL-GUIDE.html#en).

![First launch of the portable edition](docs/welcome.en.png)

Use the read-only log inspector if a monitor is already running. Its overview now separates input checks, price evidence and prior activity. A stock sighting never authorizes a launch. Press F5 to read the same two local files again.

## Code signing policy

Look for a signed stable build on the original releases page. Never distribute unsigned review packages. See our [signing roles, acceptance steps and privacy policy](SECURITY.md#code-signing-policy).

Manual refresh and live follow both remember the last verified log prefix for this window. A shorter or rewritten history hides the result even if the status file agrees. Verify any legitimate rotation before reopening.

## Start in the demo

1. Use the official **windows-x64-portable** ZIP. Source archives need compilation. The bundled SDK requires [Microsoft Visual C++ v14 x64](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist?view=msvc-170) on your system. The app installs nothing.
2. Compare the ZIP SHA-256 with the release record and extract the entire archive into a new local folder. Open **CapacityWatch.exe → Properties → Digital Signatures → Details**. Check signature validity, the expected publisher and timestamp before running. Keep `bridge` and `ocw-runtime` in place.
3. Click **English** in the lower left if needed. Choose **Open demo**. Select **Both empty**, then **Primary ready** to see an in-app alert. The demo uses no account, network or desktop notifications.
4. Use **Quick start → Check package** for an offline SDK test. To monitor, save a source in **Connection**, then use **Check now** or **Start watch**. Pause or close the window to stop. No service, sign-in task or silent restart is installed.

## What's new in this local build

- [Check reliability over 24 hours, 7 days and 30 days](docs/STABILITY.md). The separate log inspector distinguishes observations, known availability, unknowns and recorded submissions. Inventory and usage reads have separate indicators. A readable capacity pair can coexist with incomplete cost information. Direct mode tracks completed checks separately from its most recent 180 details.
- A new direct-read marker survives interruption. Timeouts and rate limits back off. After a disruption, the first fresh pair is observation-only. A separate new pair and the usual checks remain necessary for any action.
- Guided setup helps choose your own region and AD. Changing the directory entry clears the old AD. The suggestions come from a bundled catalog. Availability depends on your account.
- Diagnostics explains what to check next. You can preview a fixed-field local summary before saving. It contains no profile name, file path or cloud identifier.
- Usage planner compares two alternatives for one A1, including one 50 GB boot volume. Blank usage stays unknown. All estimates clear when you leave. Billing verification is separate.
- Dry run compares a first and second report. No approval, API call or simulated submission occurs. After an uncertain prior request, reconcile it before considering another.
- Check the two pricing holds separately in the read-only log viewer. A price record alone cannot establish free eligibility.

## Monitor subscribed regions and check your home region

For Tokyo (`ap-tokyo-1`), Singapore (`ap-singapore-1`) or Seoul (`ap-seoul-1`), select an authorized profile matching your subscribed region. In Connection, list and apply the availability domain returned for your own tenancy. Save and add that source to Regions. Repeat for up to four sources. The app accepts registered OC1 commercial regions with supported domain formats.

Desktop alerts are available per source. The comparison board never creates instances. Optional one-shot provisioning works only in the tenancy’s verified home region. See the [region table](docs/HOME-REGIONS.md). Chuncheon and unverified destinations cannot proceed to launch. [Always Free Compute](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm) requires the home region. Availability does not establish eligibility or cost.

## Use existing reports

Choose **Set up a report** to read an existing local UTF-8 JSON file every ten seconds. The fixed local mapping is FORMAL for A1 1 OCPU / 6 GB and TEMP for A1 1 OCPU / 2 GB. See [report contract](docs/REPORT.md). The [synthetic input](examples/status.example.json) deliberately expires.

```powershell
.\CapacityWatch.exe --report "C:\Reports\status.json"
.\CapacityWatch.exe --inspect "C:\Reports\status.json" "C:\Reports\checks.jsonl"
```

The inspector compares a matching status file and JSONL log. It shows retained checks, complete reports, availability and the latest recorded count of attempts separately. A recorded attempt cannot confirm an instance. Press F5 to refresh. It never queries OCI, modifies the writer or sends alerts.

Choose **Follow log changes** in local report history to keep the open inspector up to date. You can also use `--inspect-live` in place of `--inspect`. File hints are checked every 15 seconds while visible. Every change goes through the full reader. The window also verifies unchanged files every five minutes. Three delayed retries handle incomplete pairs. A shorter or replaced history stops following. Verify the source and any rotation before reopening. Minimize to suspend new reads or close to end the session. This feature does not affect the other program or change its checks.

## Use an OCI profile

Prepare your own authorized API key profile in `%USERPROFILE%\.oci\config`. Follow [Oracle's instructions](https://docs.oracle.com/en-us/iaas/Content/API/Concepts/apisigningkey.htm). In **Guided setup**, use the bundled interpreter, enter the profile and matching region, choose **Read ADs**, confirm, select a domain and click **Use AD**. Check the shape settings before saving.

- Scope uses the tenant root. Use only an authorized account. **Check home** compares tenancy identity with region subscriptions. In an eligible home region it also reads the subscription and A1 quota. A result cannot verify billing or eligibility.
- The default watch checks every 300 seconds after completion. Rate limits and connection failures delay checks. A new session requires permission before connecting.
- **Regions** runs up to four sources sequentially. Save and add each region or select local files. Files added directly to the board are silent. A matching main source shares history and rate limits. Either source can mute alerts on the board. Check the source list before approving. The board never creates instances or forwards alerts.
- **History** groups up to 180 checks by time. Only known outcomes count toward the observed availability share. Historical samples do not predict future capacity.
- Alerts follow the preferred usable shape. An explicit primary shortage is required before choosing the fallback. Repeated, stale and incomplete reports do not trigger extra alerts. Windows notification preferences apply.
- [Telegram or email forwarding](docs/FORWARDING.md) is off by default. A current single-source OCI watch with the bundled runtime can opt in for the session. Credentials stay in process memory and are never saved to app preferences. Stops and automatic pauses clear forwarding consent.
- **Check now** requires a paused watch. A manual check neither launches an instance nor forwards an alert. After a pause, any new forwarding or launch needs fresh consent.

## Optional one-shot launch

**Off by default.** Only the bundled runtime and a single direct home-region A1 watch can submit. Prefers 1 OCPU / 6 GB. Only explicit shortage enables the 1 OCPU / 2 GB fallback. Both plans require independent, signed v2 evidence of zero cost without credits. Confirm the reviewer fingerprint separately, verify the selected AD, tenant and resources, complete cloud preflight and opt in for this session. Earlier approvals are invalid. The **Dry run** is offline.

The app checks the original JSON before the SDK converts values. Contradictory fractional limits, duplicate keys or ambiguous types stop the attempt. A change to the configured API fingerprint or key file path after preflight requires a new check and consent. This does not protect against replacement of key contents at the same path on a compromised machine.

An upgraded account, missing information, unsupported subscription, usage, pending work or a price conflict stops submission. The one-shot record is shared by profiles and regions for one Windows user. Never use multiple launchers or devices. A real submission may incur charges if evidence is inaccurate or conditions change. No software can guarantee a future zero invoice. If zero cost is essential and unverified, leave creation off. On unknown outcomes, reconcile in the OCI console. Do not delete or restore the `once` directory to retry. Read [the scope and constraints](docs/AUTO.md) and [Oracle's terms](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm).

## Build and test

Use a local Windows x64 checkout with .NET Framework 4.8. The basic viewer builds without Python. For SDK tests use a separate CPython 3.12 x64 with the pinned wheels, or the verified bundled interpreter from the [portable build](docs/PORTABLE.md).

```powershell
.\build.cmd
.\test.cmd
.\test.cmd .\build\ocw-runtime\python.exe --sdk
.\build\Checks.exe --bundle-checks
```

Use a fresh folder for each new version. The same Windows user shares the `v2` preferences, history and single-window lock across 0.2–0.8. Starting a direct check upgrades that source's history. 0.7 will refuse to write the newer format. To leave it untouched, use the separate log inspector only. Never restore an older history to retry a request. Back up preferences before changing versions. Preserve submission records separately. Closing the app cannot recall an accepted request or remove resources.

[Security and privacy](SECURITY.md) · [Contributing](CONTRIBUTING.md) · [MIT license](LICENSE). [Third-party components and corresponding sources](docs/THIRD-PARTY.md) retain individual licenses. Community project, unaffiliated with Oracle.
