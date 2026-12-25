# Revan VPN

A personal VPN: a WireGuard server on Azure and a Windows program that connects to it.

- `server/` - scripts pasted into Azure Cloud Shell. `step2` installs WireGuard, `step3-phone-qr` shows the phone QR code, `step5` adds the web tunnel on TCP 443. The other steps are connection checks and the UDP 443 option.
- `windows/` - the laptop program (C#). Double-click `build.cmd` to make `RevanVPN.exe`. It needs WireGuard for Windows installed.

Phones connect with the official WireGuard app.

Never add your WireGuard keys or `.conf` files to this folder.
