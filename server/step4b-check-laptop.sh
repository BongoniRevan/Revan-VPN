cat > ~/wg-laptop.sh <<'EOF'
cd /etc/wireguard
ok() { if [ "$2" = "$3" ]; then echo "$1: OK"; else echo "$1: PROBLEM"; fi; }
P=$(sed -n 's/^PrivateKey = //p' laptop.conf | wg pubkey)
S=$(wg show wg0 public-key)
ok "1 WireGuard running" "$(systemctl is-active wg-quick@wg0)" active
ok "2 Server knows the laptop key" "$(wg show wg0 peers | grep -cxF "$P")" 1
ok "3 Server key in laptop file" "$(sed -n 's/^PublicKey = //p' laptop.conf)" "$S"
R="-p udp -m multiport --dports 51820,443 -m length --length 176"
iptables -t raw -I PREROUTING 1 $R
sleep 60
N=$(iptables -t raw -nvxL PREROUTING 1 | awk '{print $1}')
iptables -t raw -D PREROUTING $R
echo "4 Connection attempts that reached the server in 60 seconds: $N"
H=$(wg show wg0 latest-handshakes | awk -v p="$P" '$1==p {print $2}')
if [ "${H:-0}" -gt 0 ]; then echo "5 Laptop connected: YES"; else echo "5 Laptop connected: NO"; fi
echo "Compare with the main WireGuard window on the laptop:"
echo "  Interface > Public key should be: $P"
echo "  Peer > Public key should be:      $S"
EOF
az vm run-command invoke -g vpn-rg -n vpn-server --command-id RunShellScript \
  --scripts @$HOME/wg-laptop.sh --query "value[0].message" -o tsv
