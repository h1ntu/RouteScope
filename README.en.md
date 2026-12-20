<p align="center">
  <img src="docs/images/RouteScope.svg" width="88" height="88" alt="">
</p>

<h1 align="center">RouteScope</h1>
<p align="center">STALZONE tunnel measurements and route selection for Steam and EXBO</p>
<p align="center"><a href="README.md">Русский</a> · <b>English</b> · <a href="docs/CHANGELOG.md">v3.1.5</a></p>
<p align="center"><b>Windows x64</b> · .NET 8 · WPF · <a href="LICENSE">MIT</a></p>

[Windows builds](https://github.com/h1ntu/RouteScope/actions/workflows/windows.yml) · [Code signing policy](docs/CODE_SIGNING.md) · Version 3.1.5 is unsigned.

RouteScope is an independent C# and WPF project. Its tunnel-selection idea comes from [STALZONE Tunnel Switcher](https://github.com/SilentBless/stalzone-tunnel-switcher) by **SilentBless**. The original application does not need to be installed.

RouteScope compares tunnel latency, jitter and failed probes. Select a row to inspect the response times, then check the game log to see which node the client actually used.

![Example node ranking and latency chart](docs/images/dashboard-en.png)

*The screenshot uses synthetic data. Your network and the time of day affect the ranking.*

## First launch

**Before using a release:** v3.1.4 and v3.1.5 bundle .NET 8.0.34, which [Microsoft stopped supporting on November 10, 2026](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core). Installing a newer runtime on Windows does not update the runtime inside those self-contained files. Both ZIPs predate the expanded license package in `main`; see the [security policy](SECURITY.md) and [redistribution checklist](docs/RELEASE-LICENSES.md).

If you already have **RouteScope-v3.1.5-win-x64.zip**, extract it to a writable folder and open `TunnelLab.exe`. The source archive is for developers.

Choose English or Russian and decide whether to animate the ASCII background. Use **⚙ Settings** next to History to change either preference later. With animation off the background stays still, including when the pointer moves. Animation also pauses when the window is minimized or inactive.

In Settings, choose **Choose GIF…** and save. This replaces all ASCII graphics and adapts the window palette to the GIF. Turning off animation holds the first frame. **Restore ASCII** returns to the default theme. The limits are 24 MB, 800 frames and 8 megapixels per frame. GIF copies remain in `%LOCALAPPDATA%\RouteScope` after reset.

GIFs at least as wide as the window in physical pixels span the header with faded edges. The top and bottom may be cropped. Narrower GIFs stay centered.

<img src="docs/images/welcome-en.png" width="400" alt="Language and animation settings">

## Compare nodes

1. Select the entire catalog or one group. Start with 60 probes per node.
2. Add an optional label, then select **Start test**. Measurements do not require administrator privileges.
3. Compare median latency, P95 and failures. When medians are close, a lower P95 indicates fewer large delays. Longer samples give more useful P99 estimates.
4. Open **History** to recall a run. The HTML report lets you compare two runs. **CSV** opens the results folder.

The score combines latency, jitter and penalties for failures and limits. Lower scores are better. Failed probes do not directly measure game packet loss or hit registration.

## Routes

Steam and EXBO have separate profiles. Manual mode uses one node. Automatic mode checks candidates from a previous test. Off leaves selection to the game.

> [!IMPORTANT]
> The optional launch component changes a Windows IFEO system setting and requires administrator approval. The setting persists after the window closes. Another launch handler may cause a conflict. Before deleting the app, use **Route → Remove component**. Turning a profile off does not uninstall the component.

Windows selects this handler by executable name, not by folder. While installed, it can also be invoked when another application with the same filename starts. This source revision leaves arguments unchanged for an unmatched or ambiguous path; compatibility with other games has not been tested. If you only need measurements, remove the component from the Route menu. Older release ZIPs have not been updated.

**Check connection** reads the game log. A matching address confirms the endpoint for that connection, but cannot establish why it was chosen.

## Local data

- `Замеры/` next to the executable stores results, labels, reports and tables. English exports use `Report.html`, `Probes.csv` and `Ranking.csv`. Russian exports use separate filenames.
- `%LOCALAPPDATA%\RouteScope\ui.json` stores display preferences.
- `%APPDATA%\TunnelLab` stores local routing profiles and launch history.

Keep private logs and configuration files out of public issues. Redact personal paths, account names and addresses from screenshots.

## Source and license

The project uses .NET 8 on Windows x64. The desktop UI is in [src](src), shared models in [Shared](Shared), the separate launch component in [launcher](launcher) and checks in [tests](tests).

### Building from source

GitHub Actions builds pushes to `main`, pull requests targeting it and `v*` tags. For a manual build, select **Actions → Windows build → Run workflow**. CI checks the notice set and checksums. Downloadable artifacts are off by default. Once the owner approves the distribution channel, enabled artifacts expire after 7 days. Releases are published separately.

Use Windows x64, PowerShell 7, the .NET 8 SDK and Visual Studio C++ desktop build tools with a Windows SDK. The first build may need NuGet access to restore NativeAOT packages.

Run `./build.ps1` from the repository root in PowerShell 7. The script builds the launch component first, runs the checks and bundles the same component with the app and .NET runtime. Each run uses its own `artifacts/<id>/` directory. The final output lists the path to `app/TunnelLab.exe` and the component SHA-256. To compare builds, record the source commit, exact SDK, NativeAOT, Windows SDK and C++ toolchain versions. The CI runner image is updated over time. A matching hash for two builds using the same tools is not proof that a public release came from this workflow.

Building does not install the component in Windows. After an upgrade, the app may report that the installed component differs from the bundled version. This affects route selection. Measurements work without the component.

RouteScope is an independent community project. It is not affiliated with EXBO or Valve. The [MIT license](LICENSE) covers RouteScope’s own work, not the entire Windows EXE. Some bundled .NET/Windows Desktop binaries are subject to separate Microsoft terms. See the [component and license map](THIRD_PARTY_NOTICES.md). Before redistributing a binary, address the applicable end-user agreement requirements; packaging notices alone does not obtain consent. See the [maintainer release checklist (Russian)](docs/RELEASE-LICENSES.md).
