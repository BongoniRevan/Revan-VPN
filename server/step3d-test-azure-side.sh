# Use only if the phone fails on Wi-Fi AND mobile data: asks Azure whether its rules let the VPN port in.
PRIV=$(az vm show -d -g vpn-rg -n vpn-server --query privateIps -o tsv)
az network watcher test-ip-flow -g vpn-rg --vm vpn-server --direction Inbound --protocol UDP \
  --local $PRIV:51820 --remote 8.8.8.8:60000 -o table
