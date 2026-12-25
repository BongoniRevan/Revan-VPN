cat > ~/wg-full.sh <<'EOF'
cd /etc/wireguard
yes() { if "$@" >/dev/null 2>&1; then echo OK; else echo PROBLEM; fi; }
NIC=$(ip route show default | awk '{print $5; exit}')
P=$(sed -n 's/^PrivateKey = //p' laptop.conf | wg pubkey)
bytes() { wg show wg0 transfer | awk -v p="$P" -v c="$1" '$1==p {print $c}'; }
count() { iptables -t "$1" -nvxL "$2" "$3" | awk '{print $1}'; }
echo "1 WireGuard running: $(yes systemctl is-active -q wg-quick@wg0)"
echo "2 Forwarding on: $(yes grep -qx 1 /proc/sys/net/ipv4/ip_forward)"
echo "3 Forward rules: in $(yes iptables -C FORWARD -i wg0 -j ACCEPT), out $(yes iptables -C FORWARD -o wg0 -j ACCEPT)"
echo "4 NAT rule: $(yes iptables -t nat -C POSTROUTING -s 10.8.0.0/24 -o $NIC -j MASQUERADE)"
echo "5 Port 443 rule: $(yes iptables -t nat -C PREROUTING -i $NIC -p udp --dport 443 -j REDIRECT --to-ports 51820)"
echo "6 Server can open websites: $(yes curl -sS -m 15 -o /dev/null https://ipinfo.io), look up names: $(yes getent hosts ipinfo.io)"
iptables -t raw -I PREROUTING 1 -i $NIC -p udp --dport 443
iptables -t raw -I PREROUTING 1 -i $NIC -p udp --dport 51820
iptables -I INPUT 1 -i wg0 -s 10.8.0.3
iptables -I FORWARD 1 -o wg0 -d 10.8.0.3
iptables -I FORWARD 1 -i wg0 -s 10.8.0.3
A=$(bytes 2); B=$(bytes 3)
sleep 60
C=$(bytes 2); D=$(bytes 3)
echo "In 60 seconds:"
echo "7 VPN packets arriving on port 51820: $(count raw PREROUTING 1), on port 443: $(count raw PREROUTING 2)"
echo "8 Laptop bytes: received $((C-A)), sent back $((D-B))"
echo "9 Laptop packets: to the server $(count filter INPUT 1), out to the internet $(count filter FORWARD 1), replies back $(count filter FORWARD 2)"
iptables -t raw -D PREROUTING -i $NIC -p udp --dport 443
iptables -t raw -D PREROUTING -i $NIC -p udp --dport 51820
iptables -D INPUT -i wg0 -s 10.8.0.3
iptables -D FORWARD -o wg0 -d 10.8.0.3
iptables -D FORWARD -i wg0 -s 10.8.0.3
H=$(wg show wg0 latest-handshakes | awk -v p="$P" '$1==p {print $2}')
if [ "${H:-0}" -gt 0 ]; then echo "10 Last laptop handshake: $(( $(date +%s) - H )) seconds ago"; else echo "10 Last laptop handshake: none since the last restart"; fi
EOF
NSG=$(az network nsg list -g vpn-rg --query "[0].name" -o tsv)
az network nsg rule list -g vpn-rg --nsg-name "$NSG" \
  --query "[].{Rule:name,Access:access,Protocol:protocol,Port:destinationPortRange}" -o table
az vm run-command invoke -g vpn-rg -n vpn-server --command-id RunShellScript \
  --scripts @$HOME/wg-full.sh --query "value[0].message" -o tsv
