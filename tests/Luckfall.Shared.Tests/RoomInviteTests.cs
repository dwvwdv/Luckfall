using Luckfall.Client;

namespace Luckfall.Shared.Tests;

public class RoomInviteTests
{
    [Theory]
    [InlineData("AB3D", "play.example.com")]
    [InlineData("老地方", "http://203.0.113.5:7350")]
    [InlineData("A", "http://[2001:db8::1]:7350")]
    public void Copied_text_can_be_pasted_back(string room, string server)
    {
        string text = RoomInvite.Text(room, server);
        Assert.True(text.Length <= RoomInvite.MaxLength);
        Assert.Equal((room, server), RoomInvite.Parse(text));
        Assert.Equal((room, server), RoomInvite.Parse($"{text}  快來。"));
        text = RoomInvite.Text(room, server, "https://play.example.com");
        Assert.True(text.Length <= RoomInvite.MaxLength);
        Assert.Equal((room, server), RoomInvite.Parse(text));
    }

    [Fact]
    public void Discord_announcement_can_be_pasted_whole() => // 文字在 backend/nakama/src/main.ts 的 announceRoom
        Assert.Equal(("PNTH", "play.example.com"), RoomInvite.Parse("甲 在「小廟」開了房，誰都可以加入。把 `PNTH@play.example.com` 貼到「線上配對」的房號欄就能進房\n還沒有遊戲就先到 <https://play.example.com>"));

    [Theory]
    [InlineData("")]
    [InlineData("AB3D")]
    [InlineData("@play.example.com")]
    [InlineData("AB3D@")]
    public void Ordinary_room_codes_are_not_invites(string text) => Assert.Null(RoomInvite.Parse(text));

    [Theory]
    [InlineData("來玩奪運：AB3D@play.example.com", true)]
    [InlineData("bob12@gmail.com", false)]
    [InlineData("奪運好玩嗎", false)]
    [InlineData("", false)]
    public void Clipboard_needs_to_mention_the_game(string text, bool expected) => Assert.Equal(expected, RoomInvite.IsFromFriend(text));

    [Fact]
    public void Lowercase_codes_work() => Assert.Equal(("AB3D", "a.b"), RoomInvite.Parse("ab3d@a.b。"));
}
