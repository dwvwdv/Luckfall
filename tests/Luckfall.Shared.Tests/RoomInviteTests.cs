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
    [InlineData("luckfall://join/AB3D@play.example.com", "AB3D", "play.example.com")]
    [InlineData("luckfall://join/%E7%A6%8F%E6%B0%A3@play.example.com", "福氣", "play.example.com")]
    [InlineData("luckfall://join/AB3D%40http%3A%2F%2F10.0.2.2%3A7350", "AB3D", "http://10.0.2.2:7350")]
    public void Links_from_the_page_become_invites(string link, string room, string server)
    {
        string text = RoomInvite.FromLink(link)!;
        Assert.True(RoomInvite.IsFromFriend(text));
        Assert.Equal((room, server), RoomInvite.Parse(text));
    }

    [Theory]
    [InlineData("https://play.example.com/#AB3D")]
    [InlineData("luckfall://join/")]
    [InlineData("luckfall://join/AB3D")]
    [InlineData("luckfall://friend/AB3D@play.example.com")]
    [InlineData("luckfall://friend/H9RDCE")]
    [InlineData("luckfall://other/AB3D@play.example.com")]
    public void Other_links_are_ignored(string link) => Assert.Null(RoomInvite.FromLink(link));

    [Theory]
    [InlineData("來玩奪運：AB3D@play.example.com", true)]
    [InlineData("bob12@gmail.com", false)]
    [InlineData("奪運好玩嗎", false)]
    [InlineData("", false)]
    public void Clipboard_needs_to_mention_the_game(string text, bool expected) => Assert.Equal(expected, RoomInvite.IsFromFriend(text));

    [Theory]
    [InlineData("http://203.0.113.5:7350", "")]
    [InlineData("a.b", "https://a.b/")]
    public void Scanned_text_leads_to_the_room(string server, string page)
    {
        string text = RoomInvite.Scan("福運", server, page);
        if (page != "") Assert.Equal("https://a.b/#%E7%A6%8F%E9%81%8B", text);
        else { Assert.True(RoomInvite.IsFromFriend(text)); Assert.Equal(("福運", server), RoomInvite.Parse(text)); }
    }

    [Fact]
    public void Lowercase_codes_work() => Assert.Equal(("AB3D", "a.b"), RoomInvite.Parse("ab3d@a.b。"));

    [Theory]
    [InlineData("H9RDCE", "play.example.com")]
    [InlineData("234567", "http://203.0.113.5:7350")]
    public void Copied_friend_code_can_be_pasted_back(string code, string server)
    {
        string text = FriendCode.Text(code, server);
        Assert.True(text.Length <= RoomInvite.MaxLength);
        Assert.Equal((code, server), FriendCode.Parse($"阿福：{text}\n快點"));
        text = FriendCode.Text(code, server, "https://play.example.com");
        Assert.True(text.Length <= RoomInvite.MaxLength);
        Assert.Equal((code, server), FriendCode.Parse(text));
        Assert.Equal((code, server), FriendCode.Parse(RoomInvite.FromLink($"luckfall://friend/{Uri.EscapeDataString($"{code}@{server}")}")!));
        // 兩種邀請不會互相認錯
        Assert.False(RoomInvite.IsFromFriend(text));
        Assert.Null(FriendCode.Parse(RoomInvite.Text("AB3D", server)));
    }

    [Theory]
    [InlineData("H9RDCE")]
    [InlineData("驗證碼 123456")]
    public void Other_codes_are_not_friend_codes(string text) => Assert.Null(FriendCode.Parse(text));

    [Fact]
    public void Copied_arena_can_be_pasted_back()
    {
        ArenaDraft draft = ArenaDraft.From(0, "小廟");
        string text = ArenaGift.Text(draft);
        Assert.Equal(draft.ToCode(), ArenaGift.Parse($"阿福：{text}\n快點")?.ToCode());
        // 舊版只傳代碼
        Assert.Equal(draft.ToCode(), ArenaGift.Parse(draft.ToCode())?.ToCode());
        Assert.False(RoomInvite.IsFromFriend(text));
        Assert.Null(FriendCode.Parse(text));
        // 名字寫得像代碼也不會認錯
        draft.Name = "LF1-abcd";
        Assert.Equal(draft.ToCode(), ArenaGift.Parse(ArenaGift.Text(draft))?.ToCode());
        Assert.Null(ArenaGift.Parse("LF1-abcd"));
        Assert.Null(ArenaGift.Parse(RoomInvite.Text("AB3D", "a.b")));
    }
}
