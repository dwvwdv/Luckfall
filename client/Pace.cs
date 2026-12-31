using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>單機的電腦對這個人是不是太弱或太強：一直名列前茅就建議換強一點的，一直墊底就建議換弱一點的。只建議，不自己換。</summary>
/// <param name="Level">這一串是和哪種電腦打的；換了難度就重新數。</param>
/// <param name="Run">正數是連續幾局名列前茅，負數是連續幾局墊底。</param>
public readonly record struct Pace(BotLevel Level, int Run)
{
    /// <summary>連續幾局才算數，一兩局可能只是運氣。</summary>
    private const int Enough = 3;

    /// <summary>又打完一局。前四分之一算名列前茅，後四分之一算墊底，人少時只看頭尾；分隊時只有輸贏，當作兩個人。</summary>
    /// <param name="rank">第幾名，1 是最高。</param>
    /// <returns>新的紀錄，以及建議換成哪一種；不必換是 null。建議過就重新數，不會每局都提。</returns>
    public (Pace Next, BotLevel? Advice) After(BotLevel level, int rank, int players)
    {
        int edge = Math.Max(1, players / 4), run = level == Level ? Run : 0;
        run = rank <= edge ? Math.Max(run, 0) + 1 : rank > players - edge ? Math.Min(run, 0) - 1 : 0;
        if (Math.Abs(run) < Enough) return (new(level, run), null);
        int next = (int)level + Math.Sign(run);
        return (new(level, 0), next is >= 0 and <= (int)BotLevel.Hard ? (BotLevel)next : null);
    }

    /// <summary>建議了卻沒說出口（結算放不下那顆按鈕）：這一串不算提過，下一局再名列前茅或墊底就再提。</summary>
    /// <param name="advice">原本要建議的難度。</param>
    public Pace Unheard(BotLevel advice) => this with { Run = Math.Sign((int)advice - (int)Level) * Enough };
}
