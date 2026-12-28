# OCI Capacity Watch

[中文](README.md) · [Windows guide](docs/QUICKSTART.md) · [Release notes](docs/RELEASE.md) · [Integrity checks](docs/PORTABLE.md)

A bilingual Windows x64 desktop monitor for two OCI Flex shapes. Compare up to four sources, see when a check is inconclusive and receive alerts when capacity changes. Works with .NET Framework 4.8.

**[v0.6.0-beta.1 for Windows](https://github.com/pangyi359-prog/oci-capacity-watch/releases/tag/v0.6.0-beta.1) · Unsigned preview · No clean Windows validation yet.** Start in the offline demo. Stop if Windows or your organization blocks the app. Keep security protections enabled. Wait for a signed release if required.

![First launch of the portable edition](docs/welcome.en.png)

## Start in the demo

1. Open [the beta release](https://github.com/pangyi359-prog/oci-capacity-watch/releases/tag/v0.6.0-beta.1) and choose the **windows-x64-portable** ZIP under Assets. The source archives require compilation. The bundled SDK needs [Microsoft Visual C++ v14 x64](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist?view=msvc-170) on your system. The app installs nothing.
2. Compare the release SHA-256 and confirm that you trust the download. A hash does not establish publisher identity. If unsigned software is permitted, extract the whole ZIP to a new local folder and double-click **CapacityWatch.exe**. Leave `bridge` and `ocw-runtime` in place. The portable build includes CPython 3.12 and the OCI SDK.
3. Click **English** in the lower left if needed. Choose **Open demo**. Select **Both empty**, then **Primary ready** to see an in-app alert. The demo uses no account, network or desktop notifications.
4. Use **Quick start → Check package** for an offline SDK test. To monitor, save a source in **Connection**, then use **Check now** or **Start watch**. Pause or close the window to stop. No service, sign-in task or silent restart is installed.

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

## Use an OCI profile

Prepare your own authorized API key profile in `%USERPROFILE%\.oci\config`. Follow [Oracle's instructions](https://docs.oracle.com/en-us/iaas/Content/API/Concepts/apisigningkey.htm). In **Set up OCI**, use the bundled interpreter, enter the profile and matching region, choose **Read ADs**, confirm, select a domain and click **Use AD**. Check the shape settings before saving.

- Scope uses the tenant root. Use only an authorized account. **Check home** compares tenancy identity with region subscriptions. In an eligible home region it also reads the subscription and A1 quota. A result cannot verify billing or eligibility.
- The default watch checks every 300 seconds after completion. Rate limits and connection failures delay checks. A new session requires permission before connecting.
- **Regions** runs up to four sources sequentially. Save and add each region or select local files. Files added directly to the board are silent. A matching main source shares history and rate limits. Either source can mute alerts on the board. Check the source list before approving. The board never creates instances or forwards alerts.
- **History** groups up to 180 checks by time. Only known outcomes count toward the observed availability share. Historical samples do not predict future capacity.
- Alerts follow the preferred usable shape. An explicit primary shortage is required before choosing the fallback. Repeated, stale and incomplete reports do not trigger extra alerts. Windows notification preferences apply.
- [Telegram or email forwarding](docs/FORWARDING.md) is off by default. A current single-source OCI watch with the bundled runtime can opt in for the session. Credentials stay in process memory and are never saved to app preferences. Stops and automatic pauses clear forwarding consent.
- **Check now** requires a paused watch. A manual check neither launches an instance nor forwards an alert. After a pause, any new forwarding or launch needs fresh consent.

## Optional one-shot launch

**Off by default.** Only the bundled runtime and a single direct home-region A1 watch can submit. Prefers 1 OCPU / 6 GB. Only explicit shortage enables the 1 OCPU / 2 GB fallback. Both plans require independent, signed v2 evidence of zero cost without credits. Confirm the reviewer fingerprint separately, verify the selected AD, tenant and resources, complete cloud preflight and opt in for this session. Earlier approvals are invalid. The **Dry run** is offline.

The preview checks the original JSON before the SDK converts values. Contradictory fractional limits, duplicate keys or ambiguous types stop the attempt. A change to the configured API fingerprint or key file path after preflight requires a new check and consent. This does not protect against replacement of key contents at the same path on a compromised machine.

An upgraded account, missing information, unsupported subscription, usage, pending work or a price conflict stops submission. The one-shot record is shared by profiles and regions for one Windows user. Never use multiple launchers or devices. A real submission may incur charges if evidence is inaccurate or conditions change. No software can guarantee a future zero invoice. If zero cost is essential and unverified, leave creation off. On unknown outcomes, reconcile in the OCI console. Do not delete or restore the `once` directory to retry. Read [the scope and constraints](docs/AUTO.md) and [Oracle's terms](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm).

## Build and test

Use a local Windows x64 checkout with .NET Framework 4.8. The basic viewer builds without Python. For SDK tests use a separate CPython 3.12 x64 with the pinned wheels, or the verified bundled interpreter from the [portable build](docs/PORTABLE.md).

```powershell
.\build.cmd
.\test.cmd
.\test.cmd .\build\ocw-runtime\python.exe --sdk
.\build\Checks.exe --bundle-checks
```

Use a fresh folder for each new version. The same Windows user shares the `v2` preferences, history and single-window lock across 0.2–0.6. Back up preferences before changing versions. Preserve submission records separately. Closing the app cannot recall an accepted request or remove resources.

[Security and privacy](SECURITY.md) · [Contributing](CONTRIBUTING.md) · [MIT license](LICENSE). [Third-party components and corresponding sources](docs/THIRD-PARTY.md) retain individual licenses. Community project, unaffiliated with Oracle.
