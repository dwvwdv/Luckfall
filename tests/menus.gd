extends SceneTree
## 把每個選單頁打開一次，字、按鈕或牌子超出畫面就失敗；頁面出錯由呼叫的人在輸出裡找 ERROR。
## 用法：godot --headless -s tests/menus.gd -- --match-seconds=6 [--handheld]，要用全新的資料夾（XDG_DATA_HOME）。
## 加上 --pages=online 就只看線上的頁面，要先有填滿資料的帳號，由 backend/tests/pages.mjs 準備。

const DESKTOP := Vector2i(1280, 720)
const PHONE := Vector2i(1600, 720)
const TWISTS: Array[String] = ["福袋滿天", "爆竹滿手", "天翻地覆", "花炮大會", "抽籤上陣", "每局不同", "夜黑風高", "聚寶盆", "一般"]

var _failed := false
var _page := ""
var _said: Array[String] = []


func _initialize() -> void:
	_run()


func _run() -> void:
	var phone := "--handheld" in OS.get_cmdline_user_args()
	# 沒有畫面時引擎會在第一格把視窗縮成 64x64，等它縮完再設
	await _wait(.1)
	root.size = PHONE if phone else DESKTOP
	var online := "--pages=online" in OS.get_cmdline_user_args()
	if online: _seed_career()
	_seed_journal()
	# 當成很後面的版本，「新東西」才會是還沒出版的那一筆：各線都會往裡面加字，擠出畫面要在出版前發現
	ProjectSettings.set_setting("application/config/version", "99.0.0")
	change_scene_to_file("res://client/Main.tscn")
	await _wait(1.5)
	# 第一次打開時可能疊著「新東西」
	if _find("知道了"): await _open("知道了", "主頁")
	_check("主頁")
	if online:
		await _online()
		print("MENUS_FAILED" if _failed else "MENUS_OK")
		quit(1 if _failed else 0)
		return
	await _open("版本 99.0.0", "新東西")
	await _open("知道了", "主頁")

	await _open("玩法", "玩法說明")
	for tab: String in ["規則與機關", "職業"]: await _open(tab, "玩法說明・" + tab)
	await _open("看示範", "看示範")
	for tab: String in ["職業", "福袋", "機關"]: await _open(tab, "看示範・" + tab)
	await _open("自己試試", "自己試試")
	await _back(3)

	# 還沒打過任何一局時也要看得到「場地絕活」，且不能把稱號頁撐大
	await _open("稱號簿", "稱號簿（未開局）")
	for tab: String in ["稱號", "場地絕活"]: await _open(tab, "稱號簿（未開局）・" + tab)
	await _back(1)

	_seed_career()
	_seed_feats()
	await _open("稱號簿", "稱號簿")
	for tab: String in ["稱號", "各職業成績", "場地絕活"]: await _open(tab, "稱號簿・" + tab)
	await _check_feats_scroll()
	# 清單最後一張已練熟，看絕活要寫出練熟與單局最多幾次
	await _open("示範", "稱號簿・看絕活")
	await _try_feats("稱號簿・看絕活", "已練熟")
	await _back(1)
	await _open("最近對局", "最近對局")
	if _find("▶ 重看") == null: _fail("最近對局沒有「重看」，假錄影的版本對不上")
	else:
		# 假錄影只有版本那一個位元組，打不開時寫在那一場的按鈕上，摘要照舊
		_find("▶ 重看").pressed.emit()
		await _wait(1)
		if _find("打不開") == null: _fail("錄影打不開時，那一場的按鈕沒有說")
		_check("最近對局，錄影打不開")
	for tab: String in ["單機", "連線", "全部"]: await _open(tab, "最近對局・" + tab)
	await _back(1)
	await _open("裝扮", "裝扮")
	await _back(2)

	await _open("設定", "設定")
	for entry: String in ["操作鈕", "喊話", "授權"] if phone else ["自訂按鍵", "喊話", "授權"]:
		await _open(entry, "設定・" + entry)
		await _back(1)
	await _back(1)

	# 每種玩法都要離開再進來一次：頁面打開時就已經選著它，和當場換過去走的是不同的路
	for twist: String in TWISTS:
		await _open("單機對戰", "單機對戰")
		await _open("玩法：", "選玩法")
		await _open(twist, "單機對戰，換成" + twist)
		await _back(1)
	await _open("單機對戰", "單機對戰")
	await _open("闖關", "闖關")
	await _open("▶ 看謝幕", "闖關・謝幕")
	await _back(2)
	await _open("看絕活", "看絕活")
	await _try_feats("看絕活", "單局最多使出")
	await _back(1)
	if not phone:
		await _open("多人同機", "多人同機")
		await _open("特別玩法：", "多人同機，選玩法")
		await _open("抽籤上陣", "多人同機，換成抽籤上陣")
		if _find("特別玩法：抽籤上陣") == null: _fail("多人同機選了抽籤上陣，按鈕沒有跟著改")
		await _open("特別玩法：", "多人同機，再選玩法")
		await _open("一般", "多人同機，換回一般")
		if _find("特別玩法：一般") == null: _fail("多人同機換回一般，按鈕沒有跟著改")
		await _back(1)
	# 結算頁的內容最多；換成分隊再打一局
	for kind: String in ["", "，分隊"]:
		# 人數一直按下去，八人之後是分隊，按到四對四；新存檔從四人開始，不能數著按幾下
		if kind != "":
			for i: int in 12:
				if _find("分隊：4對4") != null: break
				var count := _find("人數：")
				if count == null: count = _find("分隊：")
				if count == null: break
				count.pressed.emit()
				await _wait(.2)
			if _find("分隊：4對4") == null: _fail("單機的人數按不到四對四")
			_check("單機對戰" + kind)
		await _open("開始", "對局" + kind)
		if kind == "":
			await _back(1)
			await _open("設定", "暫停・設定")
			await _back(1)
			await _open("繼續", "對局")
			await _unplug()
			_check("手把斷線")
			await _open("繼續", "對局")
			if phone:
				await _killed()
				_check("接回打到一半的對局")
				await _open("繼續", "對局")
		await _settled("結算" + kind)
		await _open("走勢", "走勢" + kind)
		await _open("炸點", "炸點" + kind)
		await _open("名次", "結算" + kind)
		await _open("換職業或場地", "單機對戰")
	await _back(1)

	await _open("連線對戰", "連線對戰")
	await _open("開房間", "等待室")
	await _open("房間設定", "大廳")
	if not phone:
		await _open("加入 2P", "大廳，2P")
		await _back(1)
		await _open("2P：", "大廳，2P 已加入")
		await _start(5)
		_check("大廳，三人同機")
		if _find("3P 離開") == null: _fail("手把按 Start，3P 沒有加入")
		await _start(6)
		_check("大廳，四人同機")
		if _find("4P 離開") == null: _fail("手把按 Start，4P 沒有加入")
		await _start(5)
		if _find("4P 離開") != null or _find("3P 離開") == null: _fail("3P 離開後，4P 沒有遞補")
		await _open("3P 離開", "大廳，2P 還在")
		await _open("2P 離開", "大廳")
	for twist: String in TWISTS:
		await _open("玩法：", "大廳，選玩法")
		await _open(twist, "大廳，換成" + twist)
	# 收起房間設定回到等待室，選單鍵再打開
	await _open("回等待室", "等待室")
	await _back(1)
	if _find("回等待室") == null: _fail("等待室按選單鍵沒有打開房間設定")
	await _open("離開", "連線對戰")
	await _back(1)
	await _open("線上配對", "線上配對")

	print("MENUS_FAILED" if _failed else "MENUS_OK")
	quit(1 if _failed else 0)


## 打過幾局才有「各職業成績」；數字寫大一點，看欄位放不放得下。
func _seed_career() -> void:
	const PATH := "user://career.cfg"
	if FileAccess.file_exists(PATH): return
	var file := ConfigFile.new()
	for key: String in ["matches", "wins", "hits", "taken", "picked"]: file.set_value("total", key, 12345)
	for job: String in ["TalismanAdept", "FormationMaster", "FortuneTeller", "Commoner", "ShadowPuppeteer", "NightWatchman", "GuWitch", "Carpenter"]:
		file.set_value("played", job, 1234)
		file.set_value("won", job, 1234)
	file.save(PATH)
	# 闖完過才有「看謝幕」
	var trail := ConfigFile.new()
	trail.set_value("total", "best", 9)
	trail.set_value("total", "clears", 1000)
	trail.save("user://trail.cfg")


## 預先寫入部分學會、部分練熟的絕活紀錄，驗證三種狀態顯示與版面寬度。
func _seed_feats() -> void:
	const PATH := "user://solo.cfg"
	var file := ConfigFile.new()
	file.load(PATH)
	var sample := {"廟埕": 1, "市集": 3, "茶樓": 2, "戲台": 2, "染坊": 5, "寒江": 2, "雲海": 2}
	for place: String in sample:
		if not file.has_section_key("feat", place): file.set_value("feat", place, sample[place])
	file.save(PATH)


## 用方向鍵往下走完整份「場地絕活」清單：確認會跟著捲動，且最後一列能走到底部按鈕。
func _check_feats_scroll() -> void:
	var scroll := _find_scroll(root)
	if scroll == null:
		_fail("「稱號簿・場地絕活」找不到捲動清單")
		return
	var demos: Array[Button] = []
	_buttons(scroll, demos)
	if demos.is_empty():
		_fail("「稱號簿・場地絕活」清單裡沒有示範按鈕")
		return
	var tab := _find("場地絕活")
	if tab: tab.grab_focus()
	await _wait(.05)
	# 從分頁列往下走到最後一列「示範」，再按一下要進到底部按鈕
	for i: int in demos.size():
		await _tap(KEY_DOWN)
	if root.gui_get_focus_owner() != demos[-1]:
		_fail("「稱號簿・場地絕活」按方向鍵走不到最後一列")
	if scroll.scroll_vertical <= 0:
		_fail("「稱號簿・場地絕活」走到清單底部時沒有捲動")
	await _tap(KEY_DOWN)
	var foot := root.gui_get_focus_owner()
	if not (foot is Button and foot.text == "完成"):
		_fail("「稱號簿・場地絕活」最後一列往下沒走到底部按鈕")


## 看絕活：寫出自己的進度；找到第一段後「重播這段」與「換一段」按得下去，按完焦點留在原處、方向鍵還走得到別的按鈕。
func _try_feats(page: String, progress: String) -> void:
	if not _has_label(root, progress): _fail("「%s」沒寫出進度「%s」" % [page, progress])
	var skip: Button = null
	for i: int in 60:
		skip = _find("換一段")
		if skip != null: break
		await _wait(.25)
	if skip == null:
		_fail("「%s」一直找不到下一段，「換一段」按不下去" % page)
		return
	for text: String in ["換一段", "重播這段"]:
		var button := _find(text)
		if button == null:
			_fail("「%s」的「%s」按不下去" % [page, text])
			continue
		button.grab_focus()
		button.pressed.emit()
		await _wait(.3)
		if root.gui_get_focus_owner() != button: _fail("「%s」按了「%s」之後焦點跑掉了" % [page, text])
		_check(page + "，按了" + text)


func _has_label(node: Node, text: String) -> bool:
	if node is Label and node.is_visible_in_tree() and text in node.text: return true
	return node.get_children().any(func(c: Node) -> bool: return _has_label(c, text))


func _find_scroll(node: Node) -> ScrollContainer:
	if node is ScrollContainer and node.is_visible_in_tree(): return node
	for child: Node in node.get_children():
		var found := _find_scroll(child)
		if found != null: return found
	return null


func _tap(code: Key) -> void:
	for down: bool in [true, false]:
		var key := InputEventKey.new()
		key.keycode = code
		key.physical_keycode = code
		key.pressed = down
		Input.parse_input_event(key)
		await _wait(.02)


## 預先放滿 12 筆最長的最近對局並附上一筆有「重看」的假錄影，確保滿表加上摘要仍放得進畫面。
func _seed_journal() -> void:
	const PATH := "user://journal.cfg"
	if FileAccess.file_exists(PATH): return
	DirAccess.make_dir_recursive_absolute("user://tapes")
	var ver := 70
	var wire := FileAccess.get_file_as_string("res://shared/Net/Wire.cs")
	var m := RegEx.create_from_string("const\\s+byte\\s+Version\\s*=\\s*(\\d+)").search(wire)
	if m: ver = int(m.get_string(1))
	var tape := FileAccess.open("user://tapes/seed0.tape", FileAccess.WRITE)
	if tape:
		tape.store_8(ver)
		tape.close()
	var rows: Array = []
	for i: int in 12:
		var mode := "連線" if i % 2 == 0 else "單機"
		var outcome := "隊伍贏" if i % 3 == 0 else ("第 8 名" if i % 3 == 1 else "平手")
		rows.append(PackedStringArray(["2026-12-31 23:59", mode, "青龍白虎朱雀玄武", "皮影師", outcome, "999", "99", "99", "過眼雲煙", "seed0" if i < 2 else ""]))
	var file := ConfigFile.new()
	file.set_value("games", "rows", rows)
	file.save(PATH)


func _wait(seconds: float) -> void:
	await create_timer(seconds).timeout


func _open(text: String, page: String) -> void:
	var button := _find(text)
	if button == null:
		_fail("「%s」找不到「%s」這顆按鈕" % [_page, text])
		return
	if button.toggle_mode: button.button_pressed = true
	button.pressed.emit()
	await _wait(.5)
	await _loaded(page)
	_check(page)


## 線上的頁面要等後端回覆；等的時候也要有選著的按鈕，才能反悔。
func _loaded(page: String) -> void:
	if _loading(root): _focus("%s，等回覆時" % page)
	for i: int in 40:
		if not _loading(root): break
		await _wait(.25)


## 等對局打完、名次揭曉完；中間每隔一會兒也量一次。
func _settled(page: String) -> void:
	for i: int in 60:
		await _wait(1)
		_check("對局或揭曉中")
		var again := _find("再來一局")
		if again: break
	if _find("再來一局") == null: _fail("「%s」等不到「再來一局」" % page)
	await _wait(1.5)
	_check(page)


func _back(times: int) -> void:
	for i: int in times:
		for down: bool in [true, false]:
			var key := InputEventKey.new()
			key.keycode = KEY_ESCAPE
			key.physical_keycode = KEY_ESCAPE
			key.pressed = down
			Input.parse_input_event(key)
			await _wait(.05)
		await _wait(.4)
		await _loaded("%s，按返回之後" % _page)
		_focus("%s，按返回之後" % _page)


## 按一下手把再拔掉，單機要自己暫停。
func _unplug() -> void:
	for down: bool in [true, false]:
		var press := InputEventJoypadButton.new()
		press.button_index = JOY_BUTTON_DPAD_LEFT
		press.pressed = down
		Input.parse_input_event(press)
		await _wait(.05)
	Input.joy_connection_changed.emit(0, false)
	await _wait(.3)


## 這支手把按一下 Start。
func _start(device: int) -> void:
	for down: bool in [true, false]:
		var press := InputEventJoypadButton.new()
		press.device = device
		press.button_index = JOY_BUTTON_START
		press.pressed = down
		Input.parse_input_event(press)
		await _wait(.05)
	await _wait(.5)


## 手機在背景把遊戲收掉，再打開要接著打。
func _killed() -> void:
	root.propagate_notification(Node.NOTIFICATION_APPLICATION_PAUSED)
	await _wait(.2)
	reload_current_scene()
	for i in 100:
		await _wait(.1)
		if _find("繼續") != null: return
	print("沒有接回對局")
	_failed = true


## 疊在最上面的那一頁優先，所以從後面找起。
func _find(text: String) -> Button:
	var found: Array[Button] = []
	_buttons(root, found)
	found.reverse()
	for button: Button in found:
		if button.text == text: return button
	# 空字串是找整列都能按的那種沒有字的按鈕，不能退而求其次
	if text == "": return null
	for button: Button in found:
		if button.text.begins_with(text): return button
	return null


func _loading(node: Node) -> bool:
	# 區網找房間一直找下去，不是在等回覆；不跳過的話每次打開「連線對戰」都白等 10 秒
	if node is Label and node.is_visible_in_tree() and node.text.ends_with("……") and not node.text.begins_with("正在尋找同一個網路"): return true
	return node.get_children().any(_loading)


func _buttons(node: Node, found: Array[Button]) -> void:
	if node is Button and node.is_visible_in_tree() and not node.disabled and not node.is_queued_for_deletion(): found.append(node)
	for child: Node in node.get_children(): _buttons(child, found)


func _check(page: String) -> void:
	_page = page
	if root.get_visible_rect().size.y != DESKTOP.y: _fail("視窗大小不對：%s" % root.get_visible_rect().size)
	_measure(root, root.get_visible_rect().grow(1))
	_focus(page)


## 只用方向鍵或手把，要選得到這一頁的每一顆按鈕。對局與多人同機的按鈕本來就不給選，各有自己的按鍵。
func _focus(page: String) -> void:
	var buttons: Array[Button] = []
	_buttons(root, buttons)
	buttons = buttons.filter(func(b: Button) -> bool: return b.get_focus_mode_with_override() == Control.FOCUS_ALL)
	if buttons.is_empty(): return
	var start := root.gui_get_focus_owner()
	if start == null:
		_fail("「%s」沒有選著的按鈕" % page)
		return
	var seen: Array[Control] = [start]
	var next := 0
	while next < seen.size():
		for side: Side in [SIDE_LEFT, SIDE_TOP, SIDE_RIGHT, SIDE_BOTTOM]:
			var to := seen[next].find_valid_focus_neighbor(side)
			if to != null and not to in seen: seen.append(to)
		next += 1
	var lost: Array = buttons.filter(func(b: Button) -> bool: return not b in seen).map(func(b: Button) -> String: return b.text)
	if not lost.is_empty(): _fail("「%s」用方向鍵選不到：%s" % [page, "、".join(lost)])


func _measure(node: Node, screen: Rect2) -> void:
	# 捲動區裡的本來就會在外面；場地裡的東西不是介面
	if node is ScrollContainer or node is Node2D or node is SubViewport: return
	if node is Control:
		if not node.visible: return
		if (node is Label and node.text != "" or node is Button or node is PanelContainer) and not screen.encloses(node.get_global_rect()):
			_fail("「%s」有東西超出畫面：%s %s %s" % [_page, node.get_class(), node.get("text") if node.get("text") else "", node.get_global_rect()])
			return
	for child: Node in node.get_children(): _measure(child, screen)


func _fail(why: String) -> void:
	_failed = true
	if not why in _said: print("MENU: ", why)
	_said.append(why)


func _online() -> void:
	await _open("線上配對", "線上配對")
	await _until("開始配對")
	# 好友與開放的房間讀回來之後，這一頁會多出按鈕
	await _until("開放的房間（")
	await _until("加入 ")
	_check("線上配對，有人邀請時")
	await _open("開放的房間", "開放的房間")
	await _back(1)

	await _open("排行榜", "排行榜")
	for tab: String in ["累計奪運", "最高氣運", "只看好友", "本週奪運"]: await _open(tab, "排行榜・" + tab)
	await _back(1)

	await _open("好友", "好友")
	await _open("戰績", "和好友比戰績")
	await _open("", "從好友頁打開的對局")
	await _back(2)
	await _open("你 ", "約時間")
	# 之後的日子從早上列到晚上，比今天多一排
	await _open("明天", "約時間・明天")
	await _back(2)

	await _open("戰績", "戰績")
	await _open("", "分隊對局的詳情")
	await _back(1)
	await _open("更早的", "戰績第二頁")
	await _open("", "中途離開對局的詳情")
	await _back(2)
	await _open("戰績", "戰績")
	await _open("各場地", "各場地戰績")
	await _back(2)

	await _open("帳號", "帳號")
	await _open("登出其他裝置", "帳號，問要不要登出其他裝置")
	await _open("刪除帳號", "帳號，問要不要刪除")
	await _open("用代碼登入", "用代碼登入")
	await _open("顯示這台的代碼", "用代碼登入，顯示代碼")
	await _back(2)
	await _open("伺服器：", "選擇伺服器")
	await _back(1)
	await _open("開始配對", "配對中")
	await _open("取消", "取消配對")
	await _back(1)
	await _until("單機對戰")
	# 主頁也會讀好友名單，邀請的紙牌要一下子才出現
	await _wait(6)
	_check("主頁，有人邀請時")


## 等後端回覆；最多十秒。
func _until(text: String) -> void:
	for i: int in 40:
		if _find(text): return
		await _wait(.25)
	_fail("「%s」等不到「%s」" % [_page, text])
