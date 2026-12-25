set -u
app=com.lazyrhythm.luckfall
adb install -r "$1"; adb root; adb wait-for-device; adb shell settings put secure immersive_mode_confirmations confirmed
adb logcat -c
st() { echo "== $1 pid=$(adb shell pidof $app) focus=$(adb shell dumpsys window | grep mCurrentFocus)"; }
adb shell am start -W -n $app/com.godot.game.GodotAppLauncher
sleep 25; st 第一次開
if [ -z "$(adb shell pidof $app)" ]; then adb shell am start -n $app/com.godot.game.GodotAppLauncher; sleep 20; fi
st 換配色前
adb shell "settings put secure theme_customization_overlay_packages '{\"android.theme.customization.system_palette\":\"FF3300\",\"android.theme.customization.accent_color\":\"FF3300\",\"android.theme.customization.color_source\":\"preset\"}'"
sleep 12; st 換配色後
adb shell cmd overlay list | grep -iE "\[x\]" | head
echo "== events"; adb logcat -d -b events -v time | grep -E "wm_.*luckfall|configuration_changed|relaunch|am_kill|am_proc_died" | cut -c1-300
echo "== main"; adb logcat -d -v time | grep -iE "Config changes|CONFIG_|OnDestroy|Destroying|relaunch|Force quit|overlay|_start_success|OnGodotMain" | cut -c1-300 | head -80
