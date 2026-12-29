#!/bin/sh
# Starts two throwaway Jellyfin servers with the plugin in them: 10.11 on 18096, 12.x on 18097. "down" removes them, "bare" leaves the plugin out.
cd "$(dirname "$0")/../.."
docker rm -f join-links-10 join-links-12 >/dev/null 2>&1
[ "$1" = down ] && exit 0
bare=$1
start() {
  docker create --name "$1" -p "127.0.0.1:$3:8096" "jellyfin/jellyfin:$2" >/dev/null
  [ "$bare" = bare ] && { docker start "$1" >/dev/null; return; }
  rm -rf out/put && mkdir -p out/put/plugins/JoinLinks && cp "out/$4/Nightreel.JoinLinks.dll" out/put/plugins/JoinLinks/
  docker cp -q out/put/. "$1:/config/" && docker start "$1" >/dev/null
}
start join-links-10 10.11.5 18096 net9.0
start join-links-12 12.4 18097 net10.0
for p in 18096 18097; do
  for i in $(seq 40); do curl -sf --noproxy 127.0.0.1 "http://127.0.0.1:$p/System/Info/Public" >/dev/null && break; sleep 1; done
done
