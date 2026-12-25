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
    }

    [Theory]
    [InlineData("")]
    [InlineData("AB3D")]
    [InlineData("@play.example.com")]
    [InlineData("AB3D@")]
    public void Ordinary_room_codes_are_not_invites(string text) => Assert.Null(RoomInvite.Parse(text));

    [Fact]
    public void Lowercase_codes_work() => Assert.Equal(("AB3D", "a.b"), RoomInvite.Parse("ab3d@a.b。"));
}
