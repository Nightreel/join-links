#!/bin/sh
# Both servers side by side, then: no ticket in any log or file.
cd "$(dirname "$0")/../.." && sh tests/live/up.sh
for p in 18096 18097; do (timeout 100 node tests/live/check.mjs http://127.0.0.1:$p > /tmp/join-links-$p.log 2>&1) & done; wait
for x in 10:18096 12:18097; do
  n=join-links-${x%%:*}; log=/tmp/join-links-${x##*:}.log
  grep -v "^ok\|^TICKETS" $log; grep -c "^ok" $log
  for t in $(sed -n 's/^TICKETS //p' $log); do
    docker logs $n 2>&1 | grep -qF -- "$t" && echo "FAIL ticket in the log"
    docker exec $n grep -rlF -- "$t" /config && echo "FAIL ticket in a file"
  done
done
echo done
