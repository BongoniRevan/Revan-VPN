cat > ~/wg-check.sh <<'EOF'
cd /etc/wireguard
ok() { if [ "$2" = "$3" ]; then echo "$1: OK"; else echo "$1: PROBLEM"; fi; }
ok "1 WireGuard running" "$(systemctl is-active wg-quick@wg0)" active
ok "2 Listening port" "$(wg show wg0 listen-port)" 51820
ok "3 Server address" "$(sed -n 's/^Endpoint = //p' phone.conf)" "SERVER_IP:51820"
ok "4 Server key" "$(sed -n 's/^PublicKey = //p' phone.conf)" "$(wg show wg0 public-key)"
P=$(sed -n 's/^PrivateKey = //p' phone.conf | wg pubkey)
ok "5 Phone key" "$(wg show wg0 peers | grep -cxF "$P")" 1
iptables -I INPUT 1 -p udp --dport 51820 -j ACCEPT
sleep 60
N=$(iptables -nvxL INPUT 1 | awk '{print $1}')
iptables -D INPUT -p udp --dport 51820 -j ACCEPT
echo "6 Packets that reached the server in 60 seconds: $N"
H=$(wg show wg0 latest-handshakes | awk -v p="$P" '$1==p {print $2}')
if [ "${H:-0}" -gt 0 ]; then echo "7 Phone connected: YES"; else echo "7 Phone connected: NO"; fi
EOF
IP=$(az vm show -d -g vpn-rg -n vpn-server --query publicIps -o tsv)
sed -i "s/SERVER_IP/$IP/" ~/wg-check.sh
NSG=$(az network nsg list -g vpn-rg --query "[0].name" -o tsv)
az network nsg rule list -g vpn-rg --nsg-name "$NSG" -o table
az vm run-command invoke -g vpn-rg -n vpn-server --command-id RunShellScript \
  --scripts @$HOME/wg-check.sh --query "value[0].message" -o tsv
