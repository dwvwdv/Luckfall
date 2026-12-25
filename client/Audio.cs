using Godot;

namespace Luckfall.Client;

/// <summary>音效與背景音樂。音檔由 tools/make_audio.py 合成。</summary>
public partial class Audio(Settings settings) : Node
{
    // SkillTalisman 起的四項順序必須與 Profession 相同，ShoutFortune 起的四項與 Shouts.Lines 相同
    public enum Sound { Jump, Place, Explode, Hit, Coin, Natural, SkillTalisman, SkillFormation, SkillFortune, SkillRoll, Ward, Tick, Start, Finish, Click, Drum, Bag, Rocket, Splash, ShoutFortune, ShoutGiveBack, ShoutClose, ShoutThanks }

    private static readonly string[] Files =
        ["jump", "place", "explode", "hit", "coin", "natural", "skill_talisman", "skill_formation", "skill_fortune", "skill_roll", "ward", "tick", "start", "finish", "click", "drum", "bag", "rocket", "splash",
         "shout_fortune", "shout_giveback", "shout_close", "shout_thanks"];
    private const int Voices = 16;
    /// <summary>超過這個距離（像素）就聽不見。</summary>
    private const float Range = 620;

    private readonly AudioStream[] _streams = [.. Files.Select(f => GD.Load<AudioStream>($"res://assets/audio/{f}.wav"))];
    private readonly AudioStreamPlayer[] _voices = new AudioStreamPlayer[Voices];
    private readonly AudioStreamPlayer _music = new();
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
        var track = GD.Load<AudioStreamOggVorbis>("res://assets/audio/music.ogg");
        track.Loop = true;
        _music.Stream = track;
        AddChild(_music);
        _music.Play();
    }

    public override void _ExitTree() => Instance = null;

    public override void _Process(double delta) => _music.VolumeLinear = settings.MusicVolume;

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
