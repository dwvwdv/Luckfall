#!/bin/sh
# 檢查 autoupdate.sh 的判斷：用假的 docker、curl 與 crontab，不會碰到真的伺服器或排程。
set -eu
src=$(cd "$(dirname "$0")/.." && pwd)
t=$(mktemp -d); trap 'rm -rf "$t"' EXIT
export HOME="$t" GIT_CONFIG_GLOBAL="$t/gitconfig" T="$t"
git config --global user.name test; git config --global user.email test@example.invalid; git config --global init.defaultBranch master
mkdir "$t/bin"
cat > "$t/bin/docker" <<'S'
#!/bin/sh
echo "$LUCKFALL_VERSION $*" >> "$T/docker.log"
case "$*" in *pull*) [ ! -e "$T/no-image" ];; esac
S
cat > "$t/bin/curl" <<'S'
#!/bin/sh
cat "$T/update.json"
S
cat > "$t/bin/crontab" <<'S'
#!/bin/sh
if [ "$1" = -l ]; then cat "$T/cron" 2> /dev/null; else cat > "$T/cron.new"; mv "$T/cron.new" "$T/cron"; fi
S
printf '#!/bin/sh\n' > "$t/bin/sleep"
chmod +x "$t/bin"/*; export PATH="$t/bin:$PATH" LUCKFALL_VERSION=

release() { (cd "$t/up" && echo "$1" > backend/marker && git add -A && git commit -qm "$1" && git tag "v$1"); latest "$1"; }
latest() { printf '{"version":"%s","protocol":1,"files":{}}\n' "$1" > "$t/update.json"; }
mkdir -p "$t/up/backend"; cp "$src/update.sh" "$src/autoupdate.sh" "$t/up/backend"; cp "$src/../.gitignore" "$t/up"
printf '#!/bin/sh\n[ ! -e "$T/sick" ]\n' > "$t/up/backend/check.sh"; chmod +x "$t/up/backend/check.sh"
git init -q "$t/up"; release 1.0.9
git clone -q "$t/up" "$t/vps"; cd "$t/vps/backend"

echo "LUCKFALL_VERSION=1.0.9" > .env; echo "SECRET=keep" >> .env
run() { ./autoupdate.sh > "$t/out" 2>&1; }
expect() { grep -qx "LUCKFALL_VERSION=$1" .env && grep -q "$2" "$t/out" || { echo "失敗：$3"; cat "$t/out" .env; exit 1; }; echo "通過：$3"; }

run; expect 1.0.9 "已經是最新" "最新版不動"
test ! -e "$t/docker.log"
release 1.0.10; touch "$t/no-image"
if run; then exit 1; fi; expect 1.0.9 "拉不到" "拉不到映像時維持舊版"
rm "$t/no-image"
run; expect 1.0.10 "換成 1.0.10" "下次再試就換到新版，1.0.10 比 1.0.9 新"
grep -qx SECRET=keep .env; grep -qx 1.0.10 marker
./update.sh 1.0.9 > /dev/null; run; expect 1.0.9 "已經換過一次" "手動退回後不會又自動換上"
release 1.0.11; touch "$t/sick"
if run; then exit 1; fi; expect 1.0.11 "要退回請執行 ./update.sh 1.0.9" "換版後不正常時說明怎麼退回"
rm "$t/sick"; latest 1.0.9
run; expect 1.0.11 "比 Releases" "不會自動換成比較舊的版本"
echo mine > marker; release 1.0.12
if run; then exit 1; fi; expect 1.0.11 "自己的修改" "改過檔案時不覆蓋"
grep -qx mine marker; git checkout -q marker
echo "not found" > "$t/update.json"
if run; then exit 1; fi; expect 1.0.11 "讀不到" "讀不到版本時不動"
latest 1.0.12; sed -i 's/^LUCKFALL_VERSION=.*/LUCKFALL_VERSION=local/' .env
if run; then exit 1; fi; expect local "不是正式版" "自己建置的版本不動"

echo "5 4 * * * other job" > "$t/cron"
./autoupdate.sh on > /dev/null; ./autoupdate.sh on 5 > /dev/null
test "$(wc -l < "$t/cron")" = 2; grep -qF "17 5 * * * cd \"$t/vps/backend\"" "$t/cron"
if ./autoupdate.sh on 24 > /dev/null 2>&1; then exit 1; fi
./autoupdate.sh off > /dev/null; test "$(cat "$t/cron")" = "5 4 * * * other job"
echo "通過：啟用與停用只改自己的排程"
