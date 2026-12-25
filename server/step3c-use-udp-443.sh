cat > ~/wg-443.sh <<'EOF'
set -e
umask 077
cd /etc/wireguard
if ! grep -q 'dport 443' wg0.conf; then
  NIC=$(ip route show default | awk '{print $5; exit}')
  R="-i $NIC -p udp --dport 443 -j REDIRECT --to-ports 51820"
  systemctl stop wg-quick@wg0
  sed -i "0,/^PostDown/s/^PostDown/PostUp = iptables -t nat -A PREROUTING $R\nPostDown = iptables -t nat -D PREROUTING $R\nPostDown/" wg0.conf
  systemctl start wg-quick@wg0
fi
sed -i 's/^\(Endpoint = .*\):51820$/\1:443/' phone.conf laptop.conf
systemctl is-active -q wg-quick@wg0 && iptables -t nat -S PREROUTING | grep -q 'dport 443' && echo "PORT 443 READY"
EOF
NSG=$(az network nsg list -g vpn-rg --query "[0].name" -o tsv)
az network nsg rule create -g vpn-rg --nsg-name "$NSG" -n wireguard443 --priority 1010 \
  --direction Inbound --access Allow --protocol Udp --destination-port-ranges 443 -o none && \
az vm run-command invoke -g vpn-rg -n vpn-server --command-id RunShellScript \
  --scripts @$HOME/wg-443.sh --query "value[0].message" -o tsv
