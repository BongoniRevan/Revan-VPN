cd /tmp; S="ip netns exec cl"
get(){ rm -f got; timeout 12 $S curl -s -o /tmp/got -w '%{http_code} %{size_download}B %{speed_download}B/s\n' http://1.1.1.1/big; cmp -s /tmp/got /tmp/k/big && echo same; }
rm -f stop; $S mono t.exe k/laptop.conf Automatic > o1 2>&1 & M=$!
sleep 3; echo "open:"; get
$S iptables -A OUTPUT -o c0 -p udp -j DROP; sleep 23; echo "blocked:"; get
kill $(pgrep -x wstunnel); sleep 2; ip netns exec sv /root/w/src11/target/release/wstunnel server --log-lvl WARN --restrict-to 127.0.0.1:51820 wss://0.0.0.0:443 >/tmp/ws.log 2>&1 &
sleep 6; echo "after server restart:"; get
touch stop; wait $M; tail -n +2 o1
