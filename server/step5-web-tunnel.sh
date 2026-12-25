cat > ~/wg-web.sh <<'EOF'
set -e
V=11.1.0
SUM=512edf4e7bb64fc133522220123514868fae75b5bae4124b53e396787276aa23
D=$(mktemp -d)
trap 'rm -rf "$D"' EXIT
curl -fsSL --retry 3 -o "$D/w.tgz" "https://github.com/erebe/wstunnel/releases/download/v$V/wstunnel_${V}_linux_amd64.tar.gz"
echo "$SUM  $D/w.tgz" | sha256sum -c --quiet
tar -xzf "$D/w.tgz" -C "$D" wstunnel
install -m 755 "$D/wstunnel" /usr/local/bin/wstunnel
cat > /etc/systemd/system/vpn-web.service <<'UNIT'
[Unit]
Description=VPN web tunnel (TCP 443 to WireGuard)
After=network-online.target wg-quick@wg0.service
Wants=network-online.target

[Service]
ExecStart=/usr/local/bin/wstunnel server --log-lvl WARN --restrict-to 127.0.0.1:51820 wss://0.0.0.0:443
Restart=always
RestartSec=2
DynamicUser=yes
AmbientCapabilities=CAP_NET_BIND_SERVICE
CapabilityBoundingSet=CAP_NET_BIND_SERVICE
NoNewPrivileges=yes
ProtectSystem=strict
ProtectHome=yes
PrivateTmp=yes
PrivateDevices=yes

[Install]
WantedBy=multi-user.target
UNIT
systemctl daemon-reload
systemctl enable -q vpn-web
systemctl restart vpn-web
sleep 3
systemctl is-active -q vpn-web && echo "SERVER PART OK"
EOF
NSG=$(az network nsg list -g vpn-rg --query "[0].name" -o tsv)
IP=$(az vm show -d -g vpn-rg -n vpn-server --query publicIps -o tsv)
az network nsg rule create -g vpn-rg --nsg-name "$NSG" -n webtunnel --priority 1020 \
  --direction Inbound --access Allow --protocol Tcp --destination-port-ranges 443 -o none && \
az vm run-command invoke -g vpn-rg -n vpn-server --command-id RunShellScript \
  --scripts @$HOME/wg-web.sh --query "value[0].message" -o tsv
for i in 1 2 3 4 5 6; do
  C=$(curl -sk -m 10 -o /dev/null -w '%{http_code}' "https://$IP/")
  [ "$C" = 400 ] && break
  sleep 10
done
if [ "$C" = 400 ]; then echo "WEB TUNNEL READY"; else echo "WEB TUNNEL PROBLEM (code $C)"; fi
