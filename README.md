# Revan VPN

A personal VPN that you run yourself: a WireGuard server on Azure, and a Windows program that connects to it. It also works on Wi-Fi that blocks normal VPN traffic.

This guide builds everything from zero. You don't need any server experience: you copy commands, paste them, and check for the message shown in each step.

**Contents:** [How it works](#how-it-works) · [What you need](#what-you-need) · [Set up the server](#1-set-up-the-server) · [Connect a phone](#2-connect-a-phone) · [Connect a Windows laptop](#3-connect-a-windows-laptop) · [Everyday use](#everyday-use) · [Troubleshooting](#troubleshooting) · [Cost and removal](#cost-and-removal) · [Security](#security) · [Files](#files)

## How it works

```mermaid
flowchart LR
    phone[Phone<br>WireGuard app] -->|UDP 51820| server[Your Azure server]
    laptop[Windows laptop<br>Revan VPN] -->|Fast: UDP| server
    laptop -->|Web: TCP 443| server
    server --> internet((Internet))
```

Websites see your server's address and country instead of your own.

The Windows program can connect in two ways:

| Connection | How it travels | When it is used |
|---|---|---|
| **Fast** | WireGuard directly, over UDP | Tried first, because it is the quickest |
| **Web** | WireGuard inside an encrypted web connection, on TCP port 443 | When the fast connection gets no answer, for example on Wi-Fi that blocks VPNs. It is slower |

## What you need

- An Azure account. Azure is Microsoft's cloud, where your server will run. If you are a student, sign up for [Azure for Students](https://azure.microsoft.com/en-us/free/students) with your university email. It comes with free credit. Other accounts work too, but check the prices first.
- A computer with a web browser.
- The devices you want to connect: a phone, a Windows laptop, or both.

### Words used in this guide

| Word | Meaning |
|---|---|
| **Server** | A computer in Azure that is always on. Your internet traffic goes through it |
| **WireGuard** | The free VPN software that this project is built on |
| **Tunnel** | One device's VPN connection to the server |
| **Key** | A secret, like a password, that lets one device use the VPN |
| **Port** | A numbered door on the server. Only the doors the VPN needs are opened |
| **Cloud Shell** | A window in the Azure website where you paste commands |

## 1. Set up the server

### Open Cloud Shell

1. Sign in to the [Azure portal](https://portal.azure.com).
2. Click the `>_` icon at the top and choose **Bash**.
3. If it asks about storage, choose **No storage account required**.

Paste each command **once**, press Enter and wait until it finishes. It can look stuck for a few minutes.

### Choose a country

Your traffic comes out in the country where the server is, so choose that first. A closer country is faster. Student accounts can only use a few regions, and they differ for each account.

1. In the Azure portal, search for **Policy**.
2. Open **Assignments**, then **Allowed resource deployment regions**, then **Parameters**.
3. Note the names under **Allowed locations**, such as `denmarkeast`. If your account doesn't have this policy, you can try any region.
4. Check which of them offer a small server. Replace `REGION1 REGION2` with your names, separated by spaces:

   ```bash
   for r in REGION1 REGION2; do
     echo "== $r"
     az vm list-skus --location $r --size Standard_B --all --output table | grep -E 'B2ats_v2|B1s '
   done
   ```

5. Look at the end of each line. `None` means the size is available to you. `NotAvailableForSubscription` means it is blocked, at least in part of that region. Choose a region where `Standard_B2ats_v2` or `Standard_B1s` shows `None`.

### Create the server

Put your region in the first line. If only B1s was available, also change `Standard_B2ats_v2` to `Standard_B1s`.

```bash
REGION=denmarkeast

az group create --name vpn-rg --location $REGION --output table && \
az vm create --resource-group vpn-rg --name vpn-server --location $REGION \
  --image Canonical:ubuntu-24_04-lts:server:latest \
  --size Standard_B2ats_v2 \
  --storage-sku Premium_LRS --os-disk-size-gb 64 \
  --public-ip-sku Standard --nsg-rule NONE \
  --admin-username azureuser --generate-ssh-keys --output table
```

Wait for `VM running`. From now on the server can use your credit. See [Cost and removal](#cost-and-removal).

Keep the names `vpn-rg` and `vpn-server`, because every script uses them. If Azure says there is no quota or capacity, try another region from your list. Other sizes may cost more. If `vpn-rg` already exists in another region and holds nothing you need, [delete it](#cost-and-removal) first.

### Install the VPN

The scripts are in the [`server`](server) folder. For each one, open the file here on GitHub, click the **Copy raw file** button above the code, paste it into Cloud Shell and press Enter.

| Order | Script | What it does | Wait for |
|---|---|---|---|
| 1 | [`step2-install-wireguard.sh`](server/step2-install-wireguard.sh) | Installs WireGuard, makes the keys for one phone and one laptop, and opens UDP port 51820 | `VPN SERVER READY` |
| 2 | [`step5-web-tunnel.sh`](server/step5-web-tunnel.sh) | Adds the web connection and opens TCP port 443. Only the Windows program uses it | `WEB TUNNEL READY` |

If you don't see the message, you can safely run the same script again. It keeps the keys it already made.

(Creating the server was step 1. The other numbers are for the phone and for checks, which come later in this guide.)

## 2. Connect a phone

1. Install the [WireGuard app](https://www.wireguard.com/install/) on the phone.
2. Make the Cloud Shell window as large as you can, then paste in [`step3-phone-qr.sh`](server/step3-phone-qr.sh). A QR code appears after about a minute.
3. In the WireGuard app, tap **+**, choose to scan a QR code, and give the tunnel a name.
4. Turn the tunnel on and open [ipinfo.io](https://ipinfo.io). It should show your server's country.
5. Type `clear` in Cloud Shell to remove the QR code from the screen.

If the code won't scan, zoom the browser out with Ctrl and minus until the whole square fits, then run the script again.

The QR code contains the phone's private key, so don't screenshot or share it.

## 3. Connect a Windows laptop

### Build the program

1. Install [WireGuard for Windows](https://www.wireguard.com/install/). Revan VPN uses it to make the connection.
2. On this repository's page, click **Code**, then **Download ZIP**. Right-click the zip and choose **Extract All**.
3. Open the `windows` folder and double-click `build.cmd`. It uses the C# compiler that comes with Windows, so there is nothing else to install.
4. When it says `APP READY`, `RevanVPN.exe` is in the same folder.

Windows may warn you, because the program isn't signed. Click **More info**, then **Run anyway**.

### Add your server

1. Show the laptop's setup in Cloud Shell:

   ```bash
   az vm run-command invoke -g vpn-rg -n vpn-server --command-id RunShellScript \
     --scripts "cat /etc/wireguard/laptop.conf" --query "value[0].message" -o tsv \
     | sed -n '/^\[Interface\]/,/^PersistentKeepalive/p'
   ```

2. Copy the text from `[Interface]` to the end of the `PersistentKeepalive` line. It contains the laptop's private key, so don't share it.
3. Open `RevanVPN.exe`, click **Yes** when Windows asks for permission, then click **Paste setup**.
4. Type `clear` in Cloud Shell.

If the laptop's tunnel is already in the WireGuard app, you can copy the setup from there instead: select the tunnel, click **Edit**, press Ctrl+A and Ctrl+C, then click **Cancel**.

### Connect

Quit any other VPN on the laptop, then click the power button. The first connection can take up to 30 seconds. When the window turns green, open [ipinfo.io](https://ipinfo.io) to check that it shows your server's country.

## Everyday use

| Window | Meaning |
|---|---|
| Grey, **Not connected** | The VPN is off |
| Green, **Connected** | Your internet goes through your server. The window says whether the connection is fast or web |
| Yellow, **Server not answering** | Your internet is paused while the program keeps trying. Click the button to disconnect |

- **Keep it on:** minimize the window. Closing it turns the VPN off.
- **Change the connection type** while disconnected. **Automatic** is right for most networks. Choose **Web** on Wi-Fi where you already know the fast connection fails.
- **Use one VPN at a time.** Turn off other VPNs and any tunnel in the WireGuard app first.
- **Use each setup on one device only.** The phone and the laptop have their own keys.

## Troubleshooting

| Problem | What to try |
|---|---|
| The phone shows data sent but none received | Try mobile data instead of Wi-Fi. If that works, the Wi-Fi is probably blocking the VPN. See UDP port 443 below |
| The phone fails on Wi-Fi and mobile data | Run `step3b`, then `step3d` |
| The laptop's fast connection fails | Set the connection type to **Web** |
| The laptop's web connection fails too | Run `step5` again and check for `WEB TUNNEL READY`. Then try another network |
| A pasted command shows errors or seems to run twice | Wait until it finishes, then paste it again once |
| A message says another VPN or tunnel is on | Quit that VPN completely, or click **Deactivate** in the WireGuard app |
| `build.cmd` says to extract the zip first | Right-click the zip, choose **Extract All**, and open `build.cmd` in the extracted folder |
| The laptop says it is connected but websites don't load | Run `step4c` |

Paste these checks into Cloud Shell the same way as the setup scripts. They don't change your setup or show private keys. Keep the VPN on while `step3b`, `step4b` or `step4c` runs.

| Script | What it checks |
|---|---|
| [`step3b-check-connection.sh`](server/step3b-check-connection.sh) | Whether the phone reaches the server |
| [`step3d-test-azure-side.sh`](server/step3d-test-azure-side.sh) | Whether Azure's rules let the VPN port in |
| [`step4b-check-laptop.sh`](server/step4b-check-laptop.sh) | Whether the laptop reaches the server over the fast connection, and whether its keys match |
| [`step4c-check-traffic.sh`](server/step4c-check-traffic.sh) | Whether traffic passes through the server and back |

**UDP port 443:** some networks block port 51820 but allow 443. Run [`step3c-use-udp-443.sh`](server/step3c-use-udp-443.sh) and wait for `PORT 443 READY`. Then edit the tunnel in the phone's WireGuard app and change the end of **Endpoint** from `:51820` to `:443`. The old port keeps working. After this, line 3 of `step3b` says `PROBLEM`, because it expects the old port. You can ignore that line.

## Cost and removal

These are the costs with Azure for Students when this guide was written, in December 2026. Check the [current offer](https://azure.microsoft.com/en-us/free/students) and [address prices](https://azure.microsoft.com/en-us/pricing/details/ip-addresses/) before you start.

| Item | Cost |
|---|---|
| Server (B2ats v2 or B1s) | Free for 12 months, for one server |
| Disk, 64 GB | Free for 12 months |
| Public IP address | About $3.65 a month, taken from your credit |
| Data | A monthly amount is free, then it uses credit. Turn the VPN off for big downloads and long videos |

After 12 months, the server and disk use credit too. You can see what you have used under **Cost Management** in the Azure portal. If the student credit runs out, Azure turns the server off.

To delete the server and everything in its resource group, run this. It can't be undone.

```bash
az group delete --name vpn-rg
```

## Security

- **Never put keys, QR codes or `.conf` files in this repository.** `.gitignore` skips the usual key files, but check before you commit.
- Your private keys are made on the server and stay in `/etc/wireguard`. The Windows program encrypts its saved copy for your Windows account.
- The server has no open SSH port. All setup goes through your Azure account, so protect that account with two-step sign-in.
- The web connection doesn't check the server's web certificate. WireGuard still encrypts the traffic and checks the server's key inside it.
- There is no kill switch. If the program closes, the laptop goes back to its normal internet connection.
- Some networks don't allow VPNs. Check the rules of the Wi-Fi you are using.

## Files

| Path | What it is |
|---|---|
| `server/` | Scripts to paste into Azure Cloud Shell |
| `windows/` | Source code of the Windows program, in C# |
| `windows/build.cmd` | Builds `RevanVPN.exe` on Windows |
| `windows/RevanVPN.csproj` | Builds it with the .NET SDK instead: `dotnet build -c Release` |
| `windows/tests/` | Development tests for the connection code on a simulated Linux network. They expect tools and folders from the original test machine, so they won't run as they are |

The web connection uses [wstunnel](https://github.com/erebe/wstunnel) on the server.
