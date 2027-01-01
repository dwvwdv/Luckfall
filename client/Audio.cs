using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>對局的配樂：明亮的場地、昏暗的場地、有水有雪或清幽的場地、熱鬧的場地。</summary>
public enum Tune { Day, Night, Stream, Fair }

/// <summary>音效與背景音樂。音檔由 tools/make_audio.py 合成。</summary>
public partial class Audio(Settings settings) : Node
{
    // SkillTalisman 起的八項順序必須與 Profession 相同，ShoutFortune 起的四項與 ShoutCatchMe 起的各項必須與 Shouts.Lines 相同
    public enum Sound { Jump, Place, Explode, Hit, Coin, Natural, SkillTalisman, SkillFormation, SkillFortune, SkillRoll, SkillShadow, SkillRewind, SkillBury, SkillBuild, Ward, Tick, Start, Finish, Click, Drum, Bag, Rocket, Splash, Whoosh, Passage, Topple, ShoutFortune, ShoutGiveBack, ShoutClose, ShoutThanks, Step, Land, Victory, Settled, Ready, Fuse, Move, Score, Chime, Firework, Simmer, Geyser, ExplodeSharp, ExplodeCrackle, ExplodeWet, ExplodeFar, Fray, StepWet, StepSnow, Stamp, Gu, Splinter, Lots, StepWood, LandWood, Bowl, BowlDrop,
        ShoutCatchMe, ShoutDontRun, ShoutTogether, ShoutRetreat, ShoutPretty, ShoutSorry, ShoutWait, ShoutHelp, ShoutHaha, ShoutNoWay, ShoutSpareMe, ShoutAgain }

    private static readonly string[] Files =
        ["jump", "place", "explode", "hit", "coin", "natural", "skill_talisman", "skill_formation", "skill_fortune", "skill_roll", "skill_shadow", "skill_rewind", "skill_bury", "skill_build", "ward", "tick", "start", "finish", "click", "drum", "bag", "rocket", "splash", "whoosh", "passage", "topple",
         "shout_fortune", "shout_giveback", "shout_close", "shout_thanks", "step", "land", "victory", "settled", "ready", "fuse", "move", "score", "chime", "firework", "simmer", "geyser", "explode_sharp", "explode_crackle", "explode_wet", "explode_far", "fray", "step_wet", "step_snow", "stamp", "gu_jar", "splinter", "lots", "step_wood", "land_wood", "bowl", "bowl_drop",
         "shout_catchme", "shout_dontrun", "shout_together", "shout_retreat", "shout_pretty", "shout_sorry", "shout_wait", "shout_help", "shout_haha", "shout_noway", "shout_spareme", "shout_again"];
    private const int Voices = 16;
    /// <summary>超過這個距離（像素）就聽不見。</summary>
    private const float Range = 620;
    private const float Silent = -80;
    /// <summary>約半個畫面寬，再遠的爆炸就在畫面外。</summary>
    private const float FarBlast = 260;
    private static readonly Sound[] Blasts = [Sound.Explode, Sound.ExplodeSharp, Sound.ExplodeCrackle];
    private Sound _lastBlast;
    /// <summary>戰鼓比配樂響，壓低一半才不會蓋過音效。</summary>
    private const float DrumLevel = .5f;
    /// <summary>環境聲只當背景，不能搶過爆竹與腳步。</summary>
    private const float AirLevel = .18f;
    /// <summary>切去別的視窗時，配樂與環境聲剩下多少；鼓聲等提示照樣聽得到。</summary>
    private const float AwayLevel = .25f;

    private readonly AudioStream[] _streams = [.. Files.Select(f => GD.Load<AudioStream>($"res://assets/audio/{f}.wav"))];
    private readonly AudioStreamPlayer[] _voices = new AudioStreamPlayer[Voices];
    /// <summary>主頁與大廳的曲子、對局的曲子。</summary>
    private readonly AudioStreamPlayer _home = new(), _battle = new();
    /// <summary>場地的環境聲。</summary>
    private readonly AudioStreamPlayer _air = new();
    /// <summary>白天聽鳥叫的場地，黃昏時換成的蟲鳴。</summary>
    private readonly AudioStreamPlayer _evening = new();
    /// <summary>各種場地的配樂與戰鼓同長同速，一起播放，只調各自的音量。順序同 <see cref="Tune"/>，最後是戰鼓。</summary>
    private readonly AudioStreamSynchronized _score = new() { StreamCount = Tunes + 1 };
    private static readonly int Tunes = Enum.GetValues<Tune>().Length;
    /// <summary>每首配樂現在的份量，加起來是 1。</summary>
    private readonly float[] _shares = new float[Tunes];
    private float _drums, _fight;
    private bool _fighting, _away;
    /// <summary>配樂與環境聲現在的份量，切換視窗時慢慢變。</summary>
    private float _near = 1;
    private Tune _tune;
    private int _next, _combo;
    private float _lastCoin = -1;

    /// <summary>場地裡的聲音與配樂都經過這裡，自己潛進水裡時一起變悶。要寫在 <see cref="PanBuses"/> 前面，靜態欄位是照順序給值的。</summary>
    private static readonly StringName World = "World";
    /// <summary>左右各分幾段聲像（加上正中央共 7 段）；最大只偏到 0.75，耳機才不會單耳無聲。</summary>
    private const int PanSteps = 3;
    private const float MaxPan = .75f, PanRange = 360f;
    private static readonly StringName[] PanBuses =
        [.. Enumerable.Range(-PanSteps, PanSteps * 2 + 1).Select(i => i == 0 ? World : (StringName)(i < 0 ? $"PanL{-i}" : $"PanR{i}"))];
    /// <summary>不經過 <see cref="World"/> 的那一套聲像：引信聲在水裡也要聽得清楚，也要聽得出在哪一邊。</summary>
    private static readonly StringName[] ClearPanBuses =
        [.. Enumerable.Range(-PanSteps, PanSteps * 2 + 1).Select(i => i == 0 ? (StringName)"Master" : (StringName)(i < 0 ? $"ClearL{-i}" : $"ClearR{i}"))];
    /// <summary>提醒與介面的聲音不經過 <see cref="World"/>，在水裡也要聽得清楚。</summary>
    private static readonly HashSet<Sound> Clear = [Sound.Tick, Sound.Start, Sound.Finish, Sound.Click, Sound.Move, Sound.Ready, Sound.Fuse, Sound.Score, Sound.Drum, Sound.Victory, Sound.Settled, Sound.Stamp, Sound.Lots];
    /// <summary>濾掉多高的聲音（Hz）：岸上等於不濾，水裡只剩低的。</summary>
    private const float Open = 20000, Muffled = 900;
    /// <summary>入水與出水各花幾秒變過去。</summary>
    private const float DiveSeconds = .2f;
    private float _depth;

    public Audio() : this(new()) { }

    public static Audio? Instance { get; private set; }

    public override void _Ready()
    {
        Instance = this;
        // 在背景開遊戲時不會收到切走的通知
        _away = !DisplayServer.WindowIsFocused();
        _near = _away ? AwayLevel : 1;
        GetViewport().GuiFocusChanged += Moved;
        // 多個爆炸同時響也不會破音；所有聲像子匯流排皆送回 Master 經過同一個限幅器
        if (AudioServer.GetBusEffectCount(0) == 0) AudioServer.AddBusEffect(0, new AudioEffectHardLimiter { CeilingDb = -1 });
        SetupBuses();
        for (int i = 0; i < Voices; i++) AddChild(_voices[i] = new());
        string[] tracks = ["music", "night", "stream", "fair", "rush"];
        for (int i = 0; i < tracks.Length; i++) _score.SetSyncStream(i, Track(tracks[i]));
        (_home.Stream, _battle.Stream) = (HomeTrack(), _score);
        AddChild(_home);
        AddChild(_battle);
        AddChild(_air);
        AddChild(_evening);
        _battle.Bus = _air.Bus = _evening.Bus = World;
        Blend();
        _home.Play();
    }

    /// <summary>建立 <see cref="World"/> 與左右聲像子匯流排（同時支援單聲道與雙聲道音檔），聲像匯進 World，再匯回 Master。</summary>
    private static void SetupBuses()
    {
        if (AudioServer.GetBusIndex(World) < 0)
        {
            int world = AudioServer.BusCount;
            AudioServer.AddBus(world);
            AudioServer.SetBusName(world, World);
            AudioServer.SetBusSend(world, "Master");
            AudioServer.AddBusEffect(world, new AudioEffectLowPassFilter());
            AudioServer.SetBusEffectEnabled(world, 0, false);
        }
        foreach ((StringName[] buses, StringName to) in ((StringName[], StringName)[])[(PanBuses, World), (ClearPanBuses, "Master")])
            for (int i = -PanSteps; i <= PanSteps; i++)
            {
                if (i == 0) continue;
                StringName name = buses[i + PanSteps];
                if (AudioServer.GetBusIndex(name) >= 0) continue;
                int bus = AudioServer.BusCount;
                AudioServer.AddBus(bus);
                AudioServer.SetBusName(bus, name);
                AudioServer.SetBusSend(bus, to);
                AudioServer.AddBusEffect(bus, new AudioEffectPanner { Pan = (float)i / PanSteps * MaxPan });
            }
    }

    /// <summary>依聲源水平偏移決定聲像分段；offsetX 為 0（介面音效、自己的動作）必回正中央。</summary>
    public static int PanSlot(float offsetX) =>
        PanSteps + (int)MathF.Round(Math.Clamp(offsetX / PanRange, -1f, 1f) * PanSteps, MidpointRounding.AwayFromZero);

    private static AudioStreamOggVorbis HomeTrack() => Track(Festival.On(DateOnly.FromDateTime(DateTime.Now)) is { Drums: true } ? "feast" : "home");

    private static AudioStreamOggVorbis Track(string name)
    {
        var track = GD.Load<AudioStreamOggVorbis>($"res://assets/audio/{name}.ogg");
        track.Loop = true;
        return track;
    }

    public override void _ExitTree()
    {
        GetViewport().GuiFocusChanged -= Moved;
        Instance = null;
    }

    private static readonly StringName[] Steps = ["ui_up", "ui_down", "ui_left", "ui_right", "ui_focus_next", "ui_focus_prev"];

    /// <summary>用鍵盤或手把移動選取時輕輕響一聲；滑鼠點選與換頁自動選取的不響。</summary>
    private void Moved(Control to)
    {
        if (Steps.Any(a => Input.IsActionPressed(a))) Play(Sound.Move);
    }

    /// <summary>最後衝刺：戰鼓加入，配樂稍微加快。</summary>
    public bool Rush { get; set; }

    /// <summary>天色多暗，0 為白天，1 為黃昏。</summary>
    public float Dusk { get; set; }

    /// <summary>自己潛在水裡。整張都在水底的場地不算，否則整局都是悶的。</summary>
    public bool Diving { get; set; }

    /// <summary>換成對局的曲子與場地的環境聲；上一首已經淡完才從頭開始。</summary>
    public void Battle(Art.Theme arena, Weather weather)
    {
        string around = Skies.Ambience(arena, weather);
        (_fighting, _tune) = (true, Skies.Tune(arena, weather));
        _air.Stream = Track(around);
        _air.Play();
        Dusk = 0;
        _evening.Stream = around == "birds" ? Track("crickets") : null;
        if (_evening.Stream != null) _evening.Play();
        if (_fight > 0) return;
        for (int i = 0; i < Tunes; i++) _shares[i] = i == (int)_tune ? 1 : 0;
        _battle.Play();
    }

    /// <summary>換回主頁的曲子。</summary>
    public void Home()
    {
        if (_fighting && _fight >= 1)
        {
            _home.Stream = HomeTrack();
            _home.Play();
        }
        _fighting = false;
    }

    private void Dive(float delta)
    {
        float was = _depth;
        _depth = Mathf.MoveToward(_depth, _fighting && Diving ? 1 : 0, delta / DiveSeconds);
        if (_depth == was) return;
        int world = AudioServer.GetBusIndex(World);
        AudioServer.SetBusEffectEnabled(world, 0, _depth > 0);
        // 音高聽起來是等比的，所以用等比內插，才不會到最後一刻才突然變悶
        ((AudioEffectLowPassFilter)AudioServer.GetBusEffect(world, 0)).CutoffHz = Open * Mathf.Pow(Muffled / Open, _depth);
    }

    public override void _Process(double delta)
    {
        Dive((float)delta);
        float step = (float)delta / 1.5f;
        _drums = Mathf.MoveToward(_drums, Rush ? 1 : 0, step);
        _fight = Mathf.MoveToward(_fight, _fighting ? 1 : 0, step);
        _near = Mathf.MoveToward(_near, _away ? AwayLevel : 1, step);
        for (int i = 0; i < Tunes; i++) _shares[i] = Mathf.MoveToward(_shares[i], i == (int)_tune ? 1 : 0, step);
        Blend();
        if (_fight >= 1 && _home.Playing) _home.Stop();
        if (_fight <= 0 && _battle.Playing)
        {
            _battle.Stop();
            _air.Stop();
            _evening.Stop();
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut) _away = true;
        else if (what == NotificationApplicationFocusIn) _away = false;
    }

    private void Blend()
    {
        // 用平方根交接，換曲途中總音量才不會凹下去
        _home.VolumeLinear = settings.MusicVolume * _near * Mathf.Sqrt(1 - _fight);
        // 戰鼓和曲子放在同一條，壓低曲子時鼓要另外算，切去別的視窗也聽得到最後衝刺
        _battle.VolumeLinear = settings.MusicVolume * Mathf.Sqrt(_fight);
        float evening = _evening.Stream != null ? Dusk : 0;
        _air.VolumeLinear = settings.SoundVolume * AirLevel * _near * _fight * Mathf.Sqrt(1 - evening);
        _evening.VolumeLinear = settings.SoundVolume * AirLevel * _near * _fight * Mathf.Sqrt(evening);
        _battle.PitchScale = 1 + _drums * .08f;
        float[] volumes = [.. _shares.Select(share => Mathf.Sqrt(share) * _near), _drums * DrumLevel];
        for (int i = 0; i < volumes.Length; i++) _score.SetSyncStreamVolume(i, Mathf.Max(Silent, Mathf.LinearToDb(volumes[i])));
    }

    /// <summary>
    /// 先找空著的，間歇泉這類長的聲音才不會響到一半被切掉；全滿時蓋掉最快響完的那個，長的聲音一樣留著。
    /// 每個聲音都會呼叫，不用 LINQ，免得混戰時一直配置記憶體。
    /// </summary>
    private int FreeVoice()
    {
        int pick = _next;
        double soonest = double.MaxValue;
        for (int i = 0; i < Voices; i++)
        {
            int k = (_next + i) % Voices;
            AudioStreamPlayer voice = _voices[k];
            if (!voice.Playing) { pick = k; break; }
            double left = (voice.Stream?.GetLength() ?? 0) - voice.GetPlaybackPosition();
            if (left < soonest) (soonest, pick) = (left, k);
        }
        _next = (pick + 1) % Voices;
        return pick;
    }

    /// <param name="offset">聲源相對於自己角色的位置；越遠越小聲，左右偏移則分到對應的聲像匯流排。</param>
    public void Play(Sound sound, Vector2 offset = default, float pitch = 1)
    {
        float volume = settings.SoundVolume * Mathf.Pow(Mathf.Max(0, 1 - offset.Length() / Range), 1.5f);
        if (volume < .01f) return;
        AudioStreamPlayer voice = _voices[FreeVoice()];
        voice.Bus = (Clear.Contains(sound) ? ClearPanBuses : PanBuses)[PanSlot(offset.X)];
        voice.Stream = _streams[(int)sound];
        voice.VolumeLinear = volume;
        voice.PitchScale = pitch * (float)GD.RandRange(.96, 1.04);
        voice.Play();
    }

    /// <summary>喊話各有自己的短句，不看畫面也聽得出喊了什麼。</summary>
    /// <param name="line"><see cref="Shouts.Lines"/> 的編號。</param>
    public void Shout(int line, Vector2 offset = default)
    {
        // 新版多出來的喊話（例如別台錄的錄影）沒有聲音，不能算到別的聲音上
        if (line < 0 || line >= Shouts.Lines.Count) return;
        Play(line <= Shouts.Thanks ? Sound.ShoutFortune + line : Sound.ShoutCatchMe + (line - Shouts.CatchMe), offset);
    }

    /// <summary>八個人混戰時一直在響，近處的輪流換，不連著用同一種；遠處與水裡的只剩悶響，聽得出離自己多遠。</summary>
    /// <param name="wet">在水池裡炸的。</param>
    /// <param name="deep">整張場地都在水底：每一聲都是水裡炸的，就不分水聲，照樣分遠近、輪流換，只是悶一點。</param>
    public void Explode(Vector2 offset, bool big, bool wet, bool deep = false)
    {
        Sound sound = wet ? Sound.ExplodeWet : Sound.ExplodeFar;
        if (!wet && offset.Length() < FarBlast)
        {
            Sound[] others = [.. Blasts.Where(b => b != _lastBlast)];
            sound = _lastBlast = others[GD.Randi() % others.Length];
        }
        Play(sound, offset, (big ? .68f : 1) * (deep ? .85f : 1));
    }

    /// <summary>連續撿取時音高逐步上升。</summary>
    public void PlayCoin(float now)
    {
        if (now - _lastCoin < .04f) return;
        _combo = now - _lastCoin < .6f ? Math.Min(_combo + 1, 10) : 0;
        _lastCoin = now;
        Play(Sound.Coin, default, 1 + _combo * .06f);
    }
}
