# 確認安卓的正式簽章金鑰能用，由 CI 與「發布」以 . 載入：
#   . tools/android_keystore.sh 金鑰要放的位置
# 讀 KEYSTORE（金鑰檔的 base64）與 PASSWORD。能用就設好 LUCKFALL_KEYSTORE、LUCKFALL_KEYSTORE_PASSWORD
# 與 LUCKFALL_KEYSTORE_ALIAS，signed=true；不能用就印出原因，signed=false。不會印出內容。
signed=false
LUCKFALL_KEYSTORE=$1
# 貼上時多帶的空白與換行不算錯
export LUCKFALL_KEYSTORE LUCKFALL_KEYSTORE_PASSWORD=$(tr -d '\r\n' <<< "$PASSWORD")
ask() { keytool -J-Duser.language=en "$@" -keystore "$LUCKFALL_KEYSTORE" -storepass:env LUCKFALL_KEYSTORE_PASSWORD 2> /dev/null < /dev/null; }
tr -d '[:space:]' <<< "$KEYSTORE" | base64 -d > "$LUCKFALL_KEYSTORE" 2> /dev/null && whole=true || whole=false
case "$(head -c 4 "$LUCKFALL_KEYSTORE" | od -An -tx1 | tr -d ' ')" in
  3082*) [ $((0x$(head -c 4 "$LUCKFALL_KEYSTORE" | tail -c 2 | od -An -tx1 | tr -d ' ') + 4)) = "$(stat -c %s "$LUCKFALL_KEYSTORE")" ] || whole=false ;; # 開頭寫著自己多長
  feedfeed) ;;
  *) whole=no ;;
esac
# 自己產生的金鑰別名不一定叫 luckfall，拿第一把能簽章的
export LUCKFALL_KEYSTORE_ALIAS=$(ask -list -v | awk '/^Alias name: / { name = substr($0, 13) } /^Entry type: PrivateKeyEntry/ { print name; exit }')
if [ -z "$KEYSTORE" ]; then why="沒有設定 ANDROID_KEYSTORE_BASE64"
elif [ $whole = no ]; then why="ANDROID_KEYSTORE_BASE64 解開後不是金鑰檔"
elif ! $whole; then why="ANDROID_KEYSTORE_BASE64 沒有貼完整"
elif [ -z "$LUCKFALL_KEYSTORE_PASSWORD" ]; then why="沒有設定 ANDROID_KEYSTORE_PASSWORD"
elif ! ask -list > /dev/null; then why="ANDROID_KEYSTORE_PASSWORD 打不開 ANDROID_KEYSTORE_BASE64 這把金鑰"
elif [ -z "$LUCKFALL_KEYSTORE_ALIAS" ]; then why="ANDROID_KEYSTORE_BASE64 裡沒有能簽章的金鑰"
elif ! ask -certreq -alias "$LUCKFALL_KEYSTORE_ALIAS" > /dev/null; then why="金鑰本身的密碼和檔案的密碼不同"
else signed=true; fi
if ! $signed; then
  unset LUCKFALL_KEYSTORE LUCKFALL_KEYSTORE_PASSWORD LUCKFALL_KEYSTORE_ALIAS
  rm -f "$1"
  echo "::warning title=安卓版沒有正式簽章::$why，這次不會發布安卓版"
fi
