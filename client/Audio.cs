using Godot;

namespace Luckfall.Client;

/// <summary>音效與背景音樂。音檔由 tools/make_audio.py 合成。</summary>
public partial class Audio(Settings settings) : Node
{
    // SkillTalisman 起的四項順序必須與 Profession 相同，ShoutFortune 起的四項與 Shouts.Lines 相同
    public enum Sound { Jump, Place, Explode, Hit, Coin, Natural, SkillTalisman, SkillFormation, SkillFortune, SkillRoll, Ward, Tick, Start, Finish, Click, Drum, Bag, Rocket, Splash, Whoosh, Passage, ShoutFortune, ShoutGiveBack, ShoutClose, ShoutThanks }

    private static readonly string[] Files =
        ["jump", "place", "explode", "hit", "coin", "natural", "skill_talisman", "skill_formation", "skill_fortune", "skill_roll", "ward", "tick", "start", "finish", "click", "drum", "bag", "rocket", "splash", "whoosh", "passage",
         "shout_fortune", "shout_giveback", "shout_close", "shout_thanks"];
    private const int Voices = 16;
    /// <summary>超過這個距離（像素）就聽不見。</summary>
    private const float Range = 620;
    private const float Silent = -80;
    /// <summary>戰鼓比配樂響，壓低一半才不會蓋過音效。</summary>
    private const float DrumLevel = .5f;

    private readonly AudioStream[] _streams = [.. Files.Select(f => GD.Load<AudioStream>($"res://assets/audio/{f}.wav"))];
    private readonly AudioStreamPlayer[] _voices = new AudioStreamPlayer[Voices];
    private readonly AudioStreamPlayer _music = new();
    /// <summary>配樂與戰鼓同步播放，戰鼓平時靜音。</summary>
    private readonly AudioStreamSynchronized _score = new() { StreamCount = 2 };
    private float _drums;
    private int _next, _combo;
    private float _lastCoin = -1;

    public Audio() : this(new()) { }

    public static Audio? Instance { get; private set; }

    public override void _Ready()
    {
        Instance = this;
        // 多個爆炸同時響也不會破音
        AudioServer.AddBusEffect(0, new AudioEffectHardLimiter { CeilingDb = -1 });
        for (int i = 0; i < Voices; i++) AddChild(_voices[i] = new());
        foreach (string name in (string[])["music", "rush"])
        {
            var track = GD.Load<AudioStreamOggVorbis>($"res://assets/audio/{name}.ogg");
            track.Loop = true;
            _score.SetSyncStream(name == "rush" ? 1 : 0, track);
        }
        _score.SetSyncStreamVolume(1, Silent);
        _music.Stream = _score;
        AddChild(_music);
        _music.Play();
    }

    public override void _ExitTree() => Instance = null;

    /// <summary>最後衝刺：戰鼓加入，配樂稍微加快。</summary>
    public bool Rush { get; set; }

    public override void _Process(double delta)
    {
        _music.VolumeLinear = settings.MusicVolume;
        float drums = Mathf.MoveToward(_drums, Rush ? 1 : 0, (float)delta / 1.5f);
        if (drums == _drums) return;
        _drums = drums;
        _score.SetSyncStreamVolume(1, Mathf.Max(Silent, Mathf.LinearToDb(drums * DrumLevel)));
        _music.PitchScale = 1 + drums * .08f;
    }

    /// <param name="offset">聲源相對於自己角色的位置；越遠越小聲。</param>
    public void Play(Sound sound, Vector2 offset = default, float pitch = 1)
    {
        float volume = settings.SoundVolume * Mathf.Pow(Mathf.Max(0, 1 - offset.Length() / Range), 1.5f);
        if (volume < .01f) return;
        // 輪流使用；全滿時蓋掉最舊的一個
        AudioStreamPlayer voice = _voices[_next];
        _next = (_next + 1) % Voices;
        voice.Stream = _streams[(int)sound];
        voice.VolumeLinear = volume;
        voice.PitchScale = pitch * (float)GD.RandRange(.96, 1.04);
        voice.Play();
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
