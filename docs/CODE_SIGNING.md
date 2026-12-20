# Code signing policy

**Current status.** RouteScope 3.2.0, 3.2.1 and builds from GitHub Actions are unsigned. No certificate provider has approved this project. A checksum can detect a changed download when compared with a trusted copy. It does not identify a publisher.

## Builds and release decisions

- [h1ntu](https://github.com/h1ntu) maintains the project and reviews external contributions. Any future signing request requires explicit approval from the maintainer after reviewing the source revision, build logs and package contents.
- The [Windows workflow](../.github/workflows/windows.yml) builds from source on a GitHub-hosted runner. Its repository token has read access to contents. It does not use signing keys, install the optional component on the runner or publish a release.
- Only a reviewed release from this repository is a candidate for signing. Pull requests build and test without uploading a downloadable ZIP. Other CI runs do not distribute artifacts by default either. [GitHub Releases](https://github.com/h1ntu/RouteScope/releases) is separate: a green CI run is not an attestation that either legacy ZIP came from that run. See [SECURITY.md](../SECURITY.md) before using older binaries.
- The Windows executable includes a separately built launch component. The component is optional at runtime. Both binaries must be accounted for before signing is enabled.

## Privacy and system changes

From 3.2.1 the desktop app contacts GitHub Releases when you request an update check or enable checking at startup. Downloads require confirmation. GitHub receives your IP address and the application version in the user agent. See [GitHub privacy](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement).

RouteScope requests the public tunnel catalog over HTTPS and sends timing probes to tunnel endpoints when you use network features. Automatic route selection can make these requests at game launch, even when the main window is closed. The remote services can see your network address. Their handling of network traffic is outside RouteScope's control.

Preferences and imported GIFs are stored under `%LOCALAPPDATA%\RouteScope`. Reports and measurements are stored in `Замеры` next to the executable. Local profiles and launch logs under `%APPDATA%\TunnelLab` may include paths, timestamps, route addresses and diagnostic details. Connection verification reads the local game log. Do not post unredacted logs or reports in issues.

Measurements do not require administrator privileges. Installing the optional launch component requires administrator consent and changes a persistent Windows Image File Execution Options (IFEO) setting for the game. It can conflict with other launch handlers. Disabling a route profile does not remove this setting. Use **Route → Remove component** before deleting RouteScope.
