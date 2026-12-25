for n in cl sv; do for p in $(ip netns pids $n 2>/dev/null); do kill $p; done; done
for i in $(seq 30); do [ -z "$(ip netns pids sv 2>/dev/null)$(ip netns pids cl 2>/dev/null)" ] && break; sleep .1; done
