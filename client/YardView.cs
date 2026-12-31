using Godot;
using Luckfall.Shared;

namespace Luckfall.Client;

/// <summary>
/// 大廳的等待室：房裡的人在 <see cref="Yard.Map"/> 裡走走跳跳，不能放爆竹也不能用技能。
/// 自己的位置在本機照 <see cref="PlayerMotion"/> 算，不必等伺服器；別人的照伺服器轉來的位置慢慢跟上。
/// </summary>
public partial class YardView(NetSession session) : Control
{
    private NetClient Client => session.Client;
    /// <summary>用觸控玩：按鈕放在上面，下面留給圓盤與跳。進大廳時決定，中途換鍵盤也不搬來搬去。</summary>
    public bool Touch { get; } = PlayerInput.UsingTouch;
    /// <summary>上下留給大廳的字與按鈕，場地畫在中間。</summary>
    private float TopBar => Touch ? 148 : 76;
    private float BottomBar => Touch ? 40 : 112;
    /// <summary>沒在動也每隔這麼多步再送一次，漏掉的位置才補得回來。</summary>
    private const int Remind = MatchConfig.TickRate;
    /// <summary>送出準備後等伺服器回應的步數，太久沒回就當作沒送到。</summary>
    private const int Patience = 2 * MatchConfig.TickRate;

    /// <summary>現在可以準備；場地準備中時不行，和按鈕一樣。</summary>
    public Func<bool> CanReady { private get; init; } = () => true;
    /// <summary>替這台電腦上的某個人送出準備或取消。</summary>
    public Action<NetSession, bool> Readied { private get; init; } = (s, ready) => s.Client.SetReady(ready);
    private const int NameSize = 12;
    /// <summary>別人跟上伺服器位置的快慢；差太遠（例如剛回到出生點）就直接跳過去。</summary>
    private const float Follow = 14, Snap = 96;

    private readonly Node2D _world = new();
    private readonly Backdrop _backdrop = new(Yard.Map);
    private People _people = null!;
    private TouchPad _pad = null!;
    private Font _font = null!;
    private double _carry;
    private int _steps;
    private float _time;
    /// <summary>這台電腦上的人：1P 與一起進房的 2P、3P、4P。</summary>
    private readonly List<Walker> _walkers = [];
    private readonly Dictionary<int, Vector2> _shown = [];
    private readonly Dictionary<int, float> _still = [];
    private readonly Dictionary<int, Vector2> _stood = [];
    private readonly ShoutBubbles _bubbles = new();

    /// <summary>這台電腦上的一個人，位置在本機算。</summary>
    private sealed class Walker(NetSession session)
    {
        public readonly NetSession Session = session;
        public MotionState Me, Was;
        public bool Placed;
        public Stroll Sent;
        /// <summary>站上紅毯而準備好的；離開紅毯就取消，按鈕按的準備不受影響。</summary>
        public bool MatReady, OnMat;
        /// <summary>剛站上去送了準備，還沒等到伺服器說好；倒數到 0 就不等了。</summary>
        public int Asked;
        public LobbySeat? Seat => Session.Client.Lobby is { } l ? l.Seats[l.LocalSeat] : null;
    }

    public YardView() : this(new()) { }

    /// <summary>可以走動：上面沒有蓋著房間設定，也沒在打字。</summary>
    public bool Walking { get; set; } = true;

    /// <summary>說話的人頭上冒出前幾個字，全文照樣在聊天那邊。</summary>
    public void Say(ChatLine line)
    {
        if (Client.Lobby is not { } lobby || Array.FindIndex(lobby.Seats, s => s.Name == line.Name) is var seat && seat < 0) return;
        _bubbles.Say(Lineup(lobby).IndexOf(seat), line.Text, _time);
    }

    /// <summary>顏色和大廳一樣：先觀戰的人排在最後。</summary>
    private static List<int> Lineup(LobbyInfo lobby) => [.. Enumerable.Range(0, lobby.Seats.Length).OrderBy(i => lobby.Seats[i].Rest)];

    /// <summary>聊天的字從左上往下排，蓋到的是等待室上方沒有平台的那幾格，不會擋住地上的人與紅毯；誰說的另外有氣泡。</summary>
    public Rect2 ChatArea => new(GetGlobalRect().Position + new Vector2(24, TopBar), new(Mathf.Min(560, Size.X / 2), 40));

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        (MouseFilter, ClipContents) = (MouseFilterEnum.Ignore, true);
        _font = ThemeDB.GetProjectTheme()?.DefaultFont ?? ThemeDB.FallbackFont;
        AddChild(_world);
        _world.AddChild(_backdrop);
        // 照加入的順序疊，不用 ZIndex：大廳的紙蓋在等待室上面，等待室的東西不能跑到紙的前面或背景後面
        _world.AddChild(new AirView(Yard.Map));
        _world.AddChild(new ArenaView(Yard.Map));
        _world.AddChild(new WindView(Yard.Map));
        _world.AddChild(_people = new(this));
        _pad = new TouchPad(Profession.Commoner, false, false, bare: true, walkOnly: true);
        _pad.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_pad);
        _backdrop.Fade(int.MaxValue);
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;
        Fit();
        bool touch = Walking && PlayerInput.UsingTouch;
        // 收起來時放開手指，角色才不會自己一直走
        if (_pad.Visible && !touch) _pad.ReleaseAll();
        _pad.Visible = touch;
        // 一起進房的人進出時跟著增減；鍵盤與手把照對局時的分法分給大家
        NetSession[] here = [session, .. session.Guests];
        _walkers.RemoveAll(w => !here.Contains(w.Session));
        foreach (NetSession s in here) if (!_walkers.Exists(w => w.Session == s)) _walkers.Add(new(s));
        IPilot[] pilots = _walkers.Count == 1 ? [new SolePilot()] : [.. _walkers.Select((_, i) => new CouchPilot(i))];
        bool free = Walking && !PlayerInput.Typing;
        _carry = Math.Min(_carry + delta, MatchConfig.Dt * 4);
        bool stepped = false;
        while (_carry >= MatchConfig.Dt)
        {
            _carry -= MatchConfig.Dt;
            stepped = true;
            bool tell = ++_steps % Yard.SendEvery == 0;
            for (int i = 0; i < _walkers.Count; i++)
            {
                Walker w = _walkers[i];
                if (w.Seat is not { } seat) continue;
                if (!w.Placed) (w.Me, w.Placed) = (new() { Pos = Yard.Spawn(seat.Id), Facing = 1, OnGround = true }, true);
                w.Was = w.Me;
                PlayerMotion.Step(ref w.Me, free ? pilots[i].Held() & Yard.Moves : Buttons.None, Yard.Map);
                if (tell) Tell(w, seat.Id, _steps % Remind < Yard.SendEvery);
                if (w.Asked > 0) w.Asked--;
            }
        }
        if (stepped) foreach (Walker w in _walkers) Mat(w, CanReady());
        Chase((float)delta);
        _people.QueueRedraw();
    }

    /// <summary>有變才送；站著不動時偶爾再送一次，漏掉的最後一個位置才補得回來。</summary>
    private static void Tell(Walker w, int id, bool remind)
    {
        var now = new Stroll(id, w.Me.Pos, w.Me.Vel, w.Me.Facing, w.Me.OnGround);
        if (now == w.Sent && !remind) return;
        w.Sent = now;
        w.Session.Client.Stroll(now);
    }

    /// <summary>
    /// 走上紅毯就準備，走下來就取消。被取消（自己按了取消、房主改了設定）就不會自己再準備，要走下來再站上去：
    /// 不然房主一改設定，站在紅毯上的人馬上又準備好，可能來不及看就開局了。
    /// </summary>
    private void Mat(Walker w, bool can)
    {
        if (w.Seat is not { } seat || !w.Placed) return;
        bool on = Yard.OnMat(w.Me.Pos, w.Me.OnGround);
        if (seat.Ready) w.Asked = 0;
        else if (w.Asked == 0) w.MatReady = false;
        if (on && !w.OnMat && !seat.Ready && !seat.Rest && can)
        {
            (w.MatReady, w.Asked) = (true, Patience);
            Readied(w.Session, true);
        }
        else if (!on && w.OnMat && w.MatReady)
        {
            (w.MatReady, w.Asked) = (false, 0);
            if (seat.Ready) Readied(w.Session, false);
        }
        w.OnMat = on;
    }

    /// <summary>別人朝伺服器最後說的位置移過去。</summary>
    private void Chase(float delta)
    {
        foreach (Stroll s in session.Client.Yard)
        {
            Vector2 to = V(s.Pos);
            Vector2 at = _shown.TryGetValue(s.Id, out Vector2 was) && was.DistanceTo(to) < Snap ? was.Lerp(to, 1 - Mathf.Exp(-Follow * delta)) : to;
            _shown[s.Id] = at;
        }
    }

    private static Vector2 V(Vec2 v) => new(v.X, v.Y);

    /// <summary>場地放大到整數倍，夾在上下兩排字中間；遠景鋪滿整個畫面。</summary>
    private void Fit()
    {
        Vector2 map = new(Yard.Map.PixelWidth, Yard.Map.PixelHeight);
        Vector2 room = new(Size.X, Size.Y - TopBar - BottomBar);
        float fit = Mathf.Min(room.X / map.X, room.Y / map.Y), scale = fit >= 1 ? Mathf.Floor(fit) : fit;
        if (scale <= 0) return;
        _world.Scale = Vector2.One * scale;
        _world.Position = new Vector2((Size.X - map.X * scale) / 2, TopBar + (room.Y - map.Y * scale) / 2).Round();
        _backdrop.Follow(map / 2 - (_world.Position + map * scale / 2 - Size / 2) / scale, Size / scale);
    }

    /// <summary>畫紅毯、人與名字。和場地一起縮放。</summary>
    private sealed partial class People(YardView yard) : Node2D
    {
        public People() : this(new()) { }

        public override void _Draw()
        {
            DrawMat();
            if (yard.Client.Lobby is not { } lobby) return;
            int[] lineup = [.. Lineup(lobby)];
            var people = new List<(LobbySeat Seat, PlayerView View, bool Mine)>();
            Dictionary<int, Stroll> seen = [];
            foreach (Stroll s in yard.Client.Yard) seen[s.Id] = s;
            for (int place = 0; place < lineup.Length; place++)
            {
                LobbySeat seat = lobby.Seats[lineup[place]];
                Walker? here = yard._walkers.Find(w => w.Placed && w.Seat?.Id == seat.Id);
                bool mine = here != null;
                // 還沒走動過的人站在出生點
                Stroll s = here != null ? new(seat.Id, Lerp(here.Was.Pos, here.Me.Pos), here.Me.Vel, here.Me.Facing, here.Me.OnGround)
                    : seen.TryGetValue(seat.Id, out Stroll got) ? got with { Pos = yard._shown.TryGetValue(got.Id, out Vector2 at) ? new(at.X, at.Y) : got.Pos }
                    : new(seat.Id, Yard.Spawn(seat.Id), default, 1, true);
                var view = new PlayerView(place, seat.Name, s.Pos, s.Vel, s.Facing, s.OnGround, false, false, false, false, seat.Profession, 0, 0, 0, 0, Trick.None, seat.Team);
                people.Add((seat, view, mine));
            }
            // 自己畫在最上面，擠在一起時也找得到
            foreach (var (seat, p, _) in people.OrderBy(p => p.Mine)) DrawPerson(p, seat.Id);
            foreach (var (seat, p, mine) in people.OrderBy(p => p.Mine)) DrawName(seat, p, mine, lobby);
            yard._bubbles.Draw(this, yard._font, new(0, 0, Yard.Map.PixelWidth, Yard.Map.PixelHeight), yard._time);
        }

        private Vec2 Lerp(Vec2 from, Vec2 to)
        {
            float t = (float)(yard._carry / MatchConfig.Dt);
            return from.DistanceTo(to) > Snap ? to : new(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t);
        }

        /// <param name="id">座位編號；站了多久跟著人，不跟著排在第幾個。</param>
        private void DrawPerson(PlayerView p, int id)
        {
            Vector2 feet = V(p.Pos).Round();
            if (!yard._stood.TryGetValue(id, out Vector2 stood) || stood != feet) (yard._stood[id], yard._still[id]) = (feet, yard._time);
            Color color = Palette.Players[p.Id];
            Effects.DrawFoot(this, feet, color);
            Art.DrawPlayer(this, p, feet, yard._time, Colors.White, rim: color, still: yard._time - yard._still.GetValueOrDefault(id, yard._time));
        }

        private void DrawName(LobbySeat seat, PlayerView p, bool mine, LobbyInfo lobby)
        {
            Font font = yard._font;
            string name = seat.Rest ? $"{seat.Name}・觀戰" : seat.Name;
            Vector2 size = font.GetStringSize(name, HorizontalAlignment.Left, -1, NameSize);
            Vector2 at = (V(p.Pos) + new Vector2(-size.X / 2, -34)).Round();
            Color ink = Palette.Players[p.Id].Darkened(.3f);
            DrawStringOutline(font, at, name, HorizontalAlignment.Left, -1, NameSize, 4, Palette.Paper);
            DrawString(font, at, name, HorizontalAlignment.Left, -1, NameSize, ink);
            // 準備好的人頭上一塊玉色牌子；房主另外標出來
            string tag = seat.Ready ? "準備好了" : lobby.Seats[lobby.HostSeat].Id == seat.Id ? "房主" : mine ? "你" : "";
            // 說話的氣泡冒在名字與牌子上面
            float above = tag == "" ? 0 : NameSize + 6;
            yard._bubbles.Avoid(p.Id, new(at.X, at.Y - NameSize - above, size.X, NameSize + above + 2));
            if (tag == "") return;
            Vector2 wide = font.GetStringSize(tag, HorizontalAlignment.Left, -1, NameSize);
            var plate = new Rect2(Mathf.Round(V(p.Pos).X - wide.X / 2 - 3), at.Y - NameSize - 16, wide.X + 6, NameSize + 4);
            DrawRect(plate, seat.Ready ? Palette.Jade : mine ? Palette.Cinnabar : Palette.InkSoft);
            DrawString(font, new(plate.Position.X + 3, plate.End.Y - 3), tag, HorizontalAlignment.Left, -1, NameSize, Palette.Paper);
        }

        /// <summary>地面正中間的紅毯，上面寫著站上來就準備。</summary>
        private void DrawMat()
        {
            const float Thick = 3;
            var carpet = new Rect2(Yard.MatLeft, Yard.MatFloor - Thick, Yard.MatRight - Yard.MatLeft, Thick + 2);
            DrawRect(carpet, Palette.Cinnabar);
            DrawRect(new Rect2(carpet.Position, new(carpet.Size.X, 1)), Palette.Gold);
            for (float x = Yard.MatLeft + 2; x < Yard.MatRight; x += 4) DrawRect(new Rect2(x, carpet.End.Y, 2, 2), Palette.Gold);
            const string Word = "站上來準備";
            Vector2 size = yard._font.GetStringSize(Word, HorizontalAlignment.Left, -1, NameSize);
            Vector2 at = new Vector2((Yard.MatLeft + Yard.MatRight - size.X) / 2, Yard.MatFloor + 14).Round();
            DrawString(yard._font, at, Word, HorizontalAlignment.Left, -1, NameSize, new Color(Palette.Paper, .8f));
        }
    }
}
