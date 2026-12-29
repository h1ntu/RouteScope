<p align="center">
  <img src="docs/images/RouteScope.svg" width="88" height="88" alt="">
</p>

<h1 align="center">RouteScope</h1>
<p align="center">STALZONE tunnel measurements and route selection for Steam and EXBO</p>
<p align="center"><a href="README.md">Русский</a> · <b>English</b> · <a href="docs/CHANGELOG.md">Changelog</a> · <a href="https://github.com/h1ntu/RouteScope/releases/latest">Download for Windows x64</a></p>
<p align="center"><b>Windows x64</b> · .NET 10 · WPF · <a href="LICENSE">MIT</a></p>

[Windows builds](https://github.com/h1ntu/RouteScope/actions/workflows/windows.yml) · [Code signing policy](docs/CODE_SIGNING.md) · Builds are currently unsigned.

RouteScope is an independent C# and WPF project. Its tunnel-selection idea comes from [STALZONE Tunnel Switcher](https://github.com/SilentBless/stalzone-tunnel-switcher) by **SilentBless**. The original application does not need to be installed.

RouteScope compares tunnel latency, jitter and failed probes. Select a row to inspect the response times, then check the game log to see which node the client actually used.

![Example node ranking and latency chart](docs/images/dashboard-en.png)

*The screenshot uses synthetic data. Your network and the time of day affect the ranking.*

## Risks before using route selection

**EXBO and anti-cheat.** We have not verified EXBO’s position on RouteScope or compatibility with Easy Anti-Cheat (EAC). We cannot rule out a blocked launch or account restrictions, including a ban. If you are unsure, use measurements alone and leave the launch component uninstalled.

**Other games and antivirus software.** Windows IFEO applies to every `start_protected_game.exe` on this computer, including other games. Even when the arguments are passed through unchanged, the helper participates in startup. Its interaction with other games’ anti-cheat systems has not been tested. Antivirus software may warn, block or quarantine it. Do not disable protection. Remove the component via **Route → Remove component** before deleting RouteScope.

## Checking for updates

Open **Settings → Check now** to check the latest stable release on GitHub. **Startup check** is off by default. Enable it and save to check when the desktop window opens. GitHub receives the request and your network address. No account is required. The optional game launch component does not check for updates.

Downloads require confirmation. Choose where to save the ZIP. RouteScope verifies the size and SHA-256 supplied by GitHub before saving. This is an integrity check, not a publisher signature. Close RouteScope and extract the archive manually. Keep the **Documents** folder with the executable. It contains licenses, notices and checksums relative to the ZIP root.

[Launch component design](docs/LAUNCH.md)

## Download

[Latest stable RouteScope release for Windows x64](https://github.com/h1ntu/RouteScope/releases/latest). Under **Assets**, download the file ending in **win-x64.zip**, extract it to a writable folder and run `TunnelLab.exe`. The .NET runtime is included. Retire versions 3.1.4 and 3.1.5. They contain an unsupported runtime and could apply a profile to an unrelated game. If an old component is installed, remove it before using the new version.

Choose English or Russian and decide whether to animate the ASCII background. Use **⚙ Settings** next to History to change either preference later. With animation off the background stays still, including when the pointer moves. Animation also pauses when the window is minimized or inactive.

In Settings, choose **Choose GIF…** and save. This replaces all ASCII graphics and adapts the window palette to the GIF. Turning off animation holds the first frame. **Restore ASCII** returns to the default theme. The limits are 24 MB, 800 frames and 8 megapixels per frame. GIF copies remain in `%LOCALAPPDATA%\RouteScope` after reset.

GIFs at least as wide as the window in physical pixels span the header with faded edges. The top and bottom may be cropped. Narrower GIFs stay centered.

<img src="docs/images/welcome-en.png" width="400" alt="Language and animation settings">

## Compare nodes

1. Select the entire catalog or one group. Start with 60 probes per node.
2. Add an optional label, then select **Start test**. Measurements do not require administrator privileges.
3. Compare median latency, P95 and failures. When medians are close, a lower P95 indicates fewer large delays. Longer samples give more useful P99 estimates.
4. Open **History** to recall a run. The HTML report lets you compare two runs. **CSV** opens the results folder.

The table uses the following score:

`0.50 × median + 0.35 × P95 + 0.15 × P99 + 1.25 × jitter + 240 × failure fraction + 5 × max(0, longest failure streak − 1) + 100 × limit fraction`

Both fractions use all probes as the denominator, on a scale of 0 to 1. One miss in 30 probes adds 8 points. Table and history jitter use the mean absolute change between adjacent successful RTT samples. The live alert “Typical RTT step” uses the median absolute change in a ten-probe window. A missing reply breaks the pair in both calculations.

The score combines latency, jitter and penalties for failures and limits. Lower scores are better. Failed probes do not directly measure game packet loss or hit registration.

## Routes

Steam and EXBO have separate profiles. Manual mode uses one node. Automatic mode checks candidates from a previous test. Off leaves selection to the game.

After updating RouteScope, open **Route** and save and apply your profile to update the launch component if needed. Skip this step if you only run measurements.

Auto mode shows the initial candidates, their source and the excluded groups. To save the full open measurement for both profiles, select **Use open measurement**, then **Apply route**. If there are no saved candidates or none qualify, Auto fetches the catalog.

In **Route → My nodes**, select up to 12 tunnels per profile. A custom list takes priority over measurements and the catalog. If none qualify, the game chooses the route. **Skip MSK2 & MSK2X in auto** controls both groups in the current profile, including when Auto checks the catalog. The filter on the main table only changes the display.

Auto mode runs up to 10 rounds in parallel across nodes. A node is dropped after its second failed probe because it can no longer reach a 90% reply rate. Each probe combines PC-to-tunnel and tunnel-to-server delay. The score weighs P90, the gap between P90 and median RTT, jitter, missed replies and limit flags. A limit on the last reply disqualifies a node. These measurements estimate connection stability and cannot predict hit registration.

**Delay weighting.** The catalog can supply `clientToTunnelRttWeight`. RouteScope ignores this field and uses a weight of 1 for both legs in the table and Auto mode. For example, 17.25 ms to the tunnel plus 5 ms to the server gives 22.25 ms. If the catalog specifies another weight, the game and RouteScope may rank nodes differently.

**How much time does Auto add to launch?** If the slowest node replies in 40 ms each round, expect about **1.3 seconds** for 10 rounds and nine 100 ms pauses. The reply already contains the tunnel-to-server delay, so it affects ranking without adding another wait.

If every node is silent, one pass ends after two timeouts in about 2.1 seconds. Replies close to one second or missed replies across different nodes can still make a pass take about 11 seconds. Without a custom shortlist, RouteScope may fetch the catalog and run a second pass. After **25 seconds**, the component signals cancellation. If selection is interrupted, RouteScope attempts to launch the game with the original arguments, without adding a tunnel address. Waiting for another concurrent launch has a separate 20-second limit. If that expires, the component stops and asks you to retry. Manual and Off skip the probes.

> [!IMPORTANT]
> The optional launch component changes a Windows IFEO system setting and requires administrator approval. The setting persists after the window closes. Another launch handler may cause a conflict. Before deleting the app, use **Route → Remove component**. Turning a profile off does not uninstall the component.

Windows selects this handler by executable name, not by folder. While installed, it can also be invoked when another application with the same filename starts. This source revision leaves arguments unchanged for an unmatched or ambiguous path; compatibility with other games has not been tested. If you only need measurements, remove the component from the Route menu. Older release ZIPs have not been updated.

**Check connection** reads the endpoint from the game log. If the client logged only an Override selection, it shows the selected endpoint with that status. An established connection line confirms the connection. RouteScope compares addresses when it can match the launch record by profile, game folder and time.

## Local data

- `Замеры/` next to the executable stores results, labels, reports and tables. English exports use `Report.html`, `Probes.csv` and `Ranking.csv`. Russian exports use separate filenames.
- `%LOCALAPPDATA%\RouteScope\ui.json` stores display preferences.
- `%APPDATA%\TunnelLab` stores local routing profiles and launch history.

Keep private logs and configuration files out of public issues. Redact personal paths, account names and addresses from screenshots.

## Source and license

The project uses .NET 10 on Windows x64. The desktop UI is in [src](src), shared models in [Shared](Shared), the separate launch component in [launcher](launcher) and checks in [tests](tests).

### Building from source

GitHub Actions builds pushes to `main`, pull requests targeting it and `v*` tags. For a manual build, select **Actions → Windows build → Run workflow**. CI checks the notice set and checksums. Downloadable artifacts are off by default. Once the owner approves the distribution channel, enabled artifacts expire after 7 days. Releases are published separately.

Use Windows x64, PowerShell 7, the .NET 10 SDK (10.0.405) and Visual Studio C++ desktop build tools with a Windows SDK. The first build may need NuGet access to restore NativeAOT packages.

Run `./build.ps1` from the repository root in PowerShell 7. The script builds the launch component first, runs the checks and bundles the same component with the app and .NET runtime. Each run uses its own `artifacts/<id>/` directory. The final output lists the path to `app/TunnelLab.exe` and the component SHA-256. To compare builds, record the source commit, exact SDK, NativeAOT, Windows SDK and C++ toolchain versions. The CI runner image is updated over time. A matching hash for two builds using the same tools is not proof that a public release came from this workflow.

Building does not install the component in Windows. After an upgrade, the app may report that the installed component differs from the bundled version. This affects route selection. Measurements work without the component.

RouteScope is an independent community project. It is not affiliated with EXBO or Valve. The [MIT license](LICENSE) covers RouteScope’s own work, not the entire Windows EXE. Some bundled .NET/Windows Desktop binaries are subject to separate Microsoft terms. See the [component and license map](THIRD_PARTY_NOTICES.md). Before redistributing a binary, address the applicable end-user agreement requirements; packaging notices alone does not obtain consent. See the [maintainer release checklist (Russian)](docs/RELEASE-LICENSES.md).
