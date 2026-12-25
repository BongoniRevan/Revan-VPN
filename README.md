# VPN

Create your own personal VPN as a university student: a WireGuard server on Azure, plus your phone and Windows laptop. Follow the steps in order. You don't need any server experience.

> **Never share your keys.** The QR code and the setup text in steps 6 and 8 contain private keys. Anyone who has them can use your VPN.

## Step 1: Get an Azure account

Sign up for [Azure for Students](https://azure.microsoft.com/en-us/free/students) with your university email. It comes with free credit.

**Cost:** the server and disk below are free for 12 months. The public IP address uses about $3.65 of your credit a month, and heavy data use takes more. These are December 2026 figures, so check the current offer.

## Step 2: Open Cloud Shell

1. Sign in to the [Azure portal](https://portal.azure.com).
2. Click the `>_` icon at the top and choose **Bash**.
3. If it asks about storage, choose **No storage account required**.

You paste all the commands below here. Paste each one once, press Enter and wait. Some take a few minutes.

## Step 3: Choose a region

The region is the country your internet will appear to come from. Each student account can only use a few.

1. In the Azure portal, search for **Policy**. Open **Assignments**, then **Allowed resource deployment regions**, then **Parameters**, and note the **Allowed locations**.
2. In Cloud Shell, run this with your own regions in place of `REGION1 REGION2`:

   ```bash
   for r in REGION1 REGION2; do
     echo "== $r"
     az vm list-skus --location $r --size Standard_B --all --output table | grep -E 'B2ats_v2|B1s '
   done
   ```

3. Choose a region where the line for `Standard_B2ats_v2` or `Standard_B1s` ends in `None`. That means you can use it.

## Step 4: Create the server

Put your region in the first line. If you only have B1s, also change `Standard_B2ats_v2` to `Standard_B1s`.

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

Wait for `VM running`. Don't change the names `vpn-rg` and `vpn-server`, because the scripts use them.

## Step 5: Install the VPN on the server

Open each file, click **Copy raw file** above the code, and paste it into Cloud Shell. Do them in this order:

1. [`step2-install-wireguard.sh`](server/step2-install-wireguard.sh): wait for `VPN SERVER READY`.
2. [`step5-web-tunnel.sh`](server/step5-web-tunnel.sh): wait for `WEB TUNNEL READY`. This lets the laptop connect on Wi-Fi that blocks normal VPN traffic.

If the message doesn't appear, run the same script again.

## Step 6: Connect your phone

1. Install the [WireGuard app](https://www.wireguard.com/install/).
2. Make the Cloud Shell window large and paste in [`step3-phone-qr.sh`](server/step3-phone-qr.sh). A QR code appears.
3. In the app, tap **+**, scan the QR code and give the tunnel a name.
4. Turn it on, then type `clear` in Cloud Shell to hide the code.

## Step 7: Build the laptop program

1. Install [WireGuard for Windows](https://www.wireguard.com/install/).
2. On this GitHub page, click **Code**, then **Download ZIP**. Right-click the zip and choose **Extract All**.
3. Open the `windows` folder and double-click `build.cmd`. If Windows warns you, click **More info**, then **Run anyway**.
4. Wait for `APP READY`. The program is `VPN.exe` in the same folder.

## Step 8: Connect your laptop

1. Paste this into Cloud Shell to show the laptop's setup:

   ```bash
   az vm run-command invoke -g vpn-rg -n vpn-server --command-id RunShellScript \
     --scripts "cat /etc/wireguard/laptop.conf" --query "value[0].message" -o tsv \
     | sed -n '/^\[Interface\]/,/^PersistentKeepalive/p'
   ```

2. Copy the text from `[Interface]` to the end of the `PersistentKeepalive` line.
3. Open `VPN.exe`, click **Yes**, then click **Paste setup**.
4. Type `clear` in Cloud Shell.
5. Quit any other VPN, then click the power button. The window turns green when you are connected. Minimize it to stay connected, because closing it turns the VPN off.

## Step 9: Check that it works

With the VPN on, open [ipinfo.io](https://ipinfo.io) on each device. It should show your server's country.

If the phone doesn't work on Wi-Fi, try mobile data, because some Wi-Fi blocks VPNs. Check that your university's rules allow VPNs on its Wi-Fi.

## Delete everything

When you no longer need the VPN, run this in Cloud Shell so that it stops using your credit. It can't be undone.

```bash
az group delete --name vpn-rg
```
