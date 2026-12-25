# client ns "cl" -- veth -- server ns "sv" (203.0.113.7); "internet" = 1.1.1.1 on sv's loopback
W=/root/w; for n in cl sv; do ip netns del $n 2>/dev/null; ip netns add $n; ip -n $n link set lo up; done
bash /root/w/wt/clean.sh; rm -f /var/run/wireguard/wg0.sock
ip link add c0 netns cl type veth peer name s0 netns sv
ip -n cl addr add 203.0.113.9/24 dev c0; ip -n cl link set c0 up; ip -n sv addr add 203.0.113.7/24 dev s0; ip -n sv link set s0 up
ip -n cl route add default via 203.0.113.7
ip -n sv addr add 1.1.1.1/32 dev lo
mkdir -p /tmp/k; cd /tmp/k; umask 077; for n in s c; do wg genkey > $n.key; wg pubkey < $n.key > $n.pub; done
ip netns exec sv wireguard-go wg0 >/dev/null 2>&1; ip netns exec sv wg set wg0 private-key s.key listen-port 51820 peer $(cat c.pub) allowed-ips 10.8.0.3/32
ip -n sv addr add 10.8.0.1/24 dev wg0; ip -n sv link set wg0 up
ip netns exec sv iptables -t nat -A PREROUTING -i s0 -p udp --dport 443 -j REDIRECT --to-ports 51820
# DNS and web on 1.1.1.1 are reachable only through the VPN
ip netns exec sv iptables -A INPUT -i s0 -d 1.1.1.1 -j DROP
ip netns exec sv dnsmasq --no-daemon --no-resolv --no-hosts --address=/example.com/9.9.9.9 --listen-address=1.1.1.1 --bind-interfaces >/tmp/dns.log 2>&1 &
head -c 60000000 /dev/urandom > /tmp/k/big; (cd /tmp/k && exec ip netns exec sv python3 -m http.server 80 --bind 1.1.1.1 >/tmp/http.log 2>&1) &
ip netns exec sv $W/src11/target/release/wstunnel server --log-lvl WARN --restrict-to 127.0.0.1:51820 wss://0.0.0.0:443 >/tmp/ws.log 2>&1 &
printf '[Interface]\nPrivateKey = %s\nAddress = 10.8.0.3/32\nDNS = 1.1.1.1\n\n[Peer]\nPublicKey = %s\nEndpoint = 203.0.113.7:51820\nAllowedIPs = 10.8.0.0/24\nPersistentKeepalive = 25\n' "$(cat c.key)" "$(cat s.pub)" > laptop.conf
