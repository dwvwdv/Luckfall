using Luckfall.Client;

namespace Luckfall.Tests;

public class KeyMapTests
{
    private static KeyMap Map() => new([[1, 2], [3], [4]]);

    [Fact]
    public void Rebinding_to_a_free_key_replaces_the_old_ones()
    {
        KeyMap m = Map();
        m.Rebind(0, 9);
        Assert.Equal("9;3;4", m.Save());
    }

    [Fact]
    public void Taking_another_actions_only_key_swaps_and_a_spare_key_is_just_removed()
    {
        KeyMap m = Map();
        m.Rebind(1, 4);
        Assert.Equal("1,2;4;3", m.Save());
        m.Rebind(1, 2);
        Assert.Equal("1;2;3", m.Save());
    }

    [Fact]
    public void Random_rebinding_never_loses_or_shares_a_key()
    {
        KeyMap m = Map();
        var random = new Random(1);
        for (int i = 0; i < 2000; i++)
        {
            int action = random.Next(3), key = random.Next(6);
            m.Rebind(action, key);
            Assert.Equal([key], m[action]);
            int[] all = [.. Enumerable.Range(0, 3).SelectMany(a => m[a])];
            Assert.Equal(all.Length, all.Distinct().Count());
            Assert.All(Enumerable.Range(0, 3), a => Assert.NotEmpty(m[a]));
        }
    }

    [Fact]
    public void Saved_keys_survive_a_round_trip_and_reset_restores_defaults()
    {
        KeyMap m = Map(), copy = Map();
        m.Rebind(2, 7);
        copy.Load(m.Save(), _ => true);
        Assert.Equal(m.Save(), copy.Save());
        copy.Reset();
        Assert.Equal("1,2;3;4", copy.Save());
    }

    [Theory]
    [InlineData("7,8;9", "7,8;9;4")]
    [InlineData("4;9", "4;9;1")] // 新動作的預設鍵已經給了別人，改用空出來的鍵
    [InlineData("7", "1,2;3;4")]
    public void Settings_from_before_an_action_was_added_are_kept(string text, string expected)
    {
        KeyMap m = Map();
        m.Load(text, _ => true, atLeast: 2);
        Assert.Equal(expected, m.Save());
    }

    [Theory]
    [InlineData("7;8;9", "7;9;4")]     // 拿掉第二個動作，最後補上新的
    [InlineData("7;8;4", "7;4;1")]     // 新動作的預設鍵被用掉，改用空著的
    [InlineData("7;8;60", "7;3;4")]    // 後來不開放的鍵換成預設
    [InlineData("7;8;7", "1,2;3;4")]
    [InlineData("7", "1,2;3;4")]
    public void Settings_from_before_an_action_was_replaced_keep_the_other_keys(string text, string expected)
    {
        KeyMap m = Map();
        m.LoadOld(text, k => k < 50, removed: 1, added: 2);
        Assert.Equal(expected, m.Save());
    }

    [Theory]
    [InlineData("")]
    [InlineData("1;2")]
    [InlineData("1;;3")]
    [InlineData("1;x;3")]
    [InlineData("1;1;3")]
    [InlineData("1;2;99")]
    public void Broken_settings_fall_back_to_defaults(string text)
    {
        KeyMap m = Map();
        m.Load(text, k => k < 50);
        Assert.Equal("1,2;3;4", m.Save());
    }
}
