cat > ~/wg-setup.sh <<'EOF'
set -e
umask 077
export DEBIAN_FRONTEND=noninteractive
apt-get -o DPkg::Lock::Timeout=300 update -qq >/dev/null
apt-get -o DPkg::Lock::Timeout=300 install -y -qq wireguard iptables >/dev/null 2>&1
echo 'net.ipv4.ip_forward=1' > /etc/sysctl.d/99-vpn.conf
sysctl -q -p /etc/sysctl.d/99-vpn.conf
cd /etc/wireguard
if [ ! -f wg0.conf ]; then
  NIC=$(ip route show default | awk '{print $5; exit}')
  for n in server phone laptop; do wg genkey > $n.key; wg pubkey < $n.key > $n.pub; done
  cat > wg0.tmp <<CONF
[Interface]
Address = 10.8.0.1/24
ListenPort = 51820
PrivateKey = $(cat server.key)
PostUp = iptables -I FORWARD -i wg0 -j ACCEPT; iptables -I FORWARD -o wg0 -j ACCEPT; iptables -t nat -A POSTROUTING -s 10.8.0.0/24 -o $NIC -j MASQUERADE
PostDown = iptables -D FORWARD -i wg0 -j ACCEPT; iptables -D FORWARD -o wg0 -j ACCEPT; iptables -t nat -D POSTROUTING -s 10.8.0.0/24 -o $NIC -j MASQUERADE

[Peer]
PublicKey = $(cat phone.pub)
AllowedIPs = 10.8.0.2/32

[Peer]
PublicKey = $(cat laptop.pub)
AllowedIPs = 10.8.0.3/32
CONF
  mv wg0.tmp wg0.conf
fi
i=2
for n in phone laptop; do
  cat > $n.conf <<CONF
[Interface]
PrivateKey = $(cat $n.key)
Address = 10.8.0.$i/32
DNS = 1.1.1.1

[Peer]
PublicKey = $(cat server.pub)
Endpoint = SERVER_IP:51820
AllowedIPs = 0.0.0.0/0, ::/0
PersistentKeepalive = 25
CONF
  i=$((i+1))
done
systemctl enable -q wg-quick@wg0
systemctl restart wg-quick@wg0
wg show wg0 listen-port | grep -q 51820 && echo "VPN SERVER READY"
EOF
NSG=$(az network nsg list -g vpn-rg --query "[0].name" -o tsv)
IP=$(az vm show -d -g vpn-rg -n vpn-server --query publicIps -o tsv)
sed -i "s/SERVER_IP/$IP/" ~/wg-setup.sh
az network nsg rule create -g vpn-rg --nsg-name "$NSG" -n wireguard --priority 1000 \
  --direction Inbound --access Allow --protocol Udp --destination-port-ranges 51820 -o none && \
az vm run-command invoke -g vpn-rg -n vpn-server --command-id RunShellScript \
  --scripts @$HOME/wg-setup.sh --query "value[0].message" -o tsv
