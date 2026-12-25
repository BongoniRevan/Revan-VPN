cd /tmp; S="ip netns exec cl"
get(){ rm -f got; timeout 12 $S curl -s -o /tmp/got -w '%{http_code} %{size_download}B %{speed_download}B/s\n' http://1.1.1.1/big; cmp -s /tmp/got /tmp/k/big && echo same; }
run(){ rm -f stop; $S mono t.exe k/laptop.conf $1 > o1 2>&1 & M=$!; }
fin(){ touch stop; wait $M; tail -n +2 o1; }
run Automatic; sleep 3; echo "open:"; get
$S iptables -A OUTPUT -o c0 -p udp -j DROP; sleep 22; echo "blocked:"; get
fin
echo "--- start on blocked wifi"; run Automatic; sleep 14; get; fin
