using Luckfall.Shared;

namespace Luckfall.Tests;

public class LanTests
{
    private static readonly LanBeacon Sample = new(42, 7777, "柳三娘", 3, true, true);

    [Fact]
    public void Beacon_survives_a_round_trip() => Assert.Equal(Sample, LanBeacon.Decode(Sample.Encode()));

    [Fact]
    public void Broken_foreign_or_other_version_beacons_are_ignored()
    {
        byte[] good = Sample.Encode();
        for (int n = 0; n < good.Length; n++) Assert.Null(LanBeacon.Decode(good[..n]));
        byte[] other = [.. good];
        other[8]++;
        Assert.Null(LanBeacon.Decode(other));
        Assert.Null(LanBeacon.Decode(new byte[5000]));
        Assert.Null(LanBeacon.Decode((Sample with { Port = 0 }).Encode()));
        var random = new Random(3);
        for (int i = 0; i < 5000; i++)
        {
            byte[] noisy = [.. good];
            for (int k = 0; k < 3; k++) noisy[random.Next(9, noisy.Length)] = (byte)random.Next(256);
            LanBeacon.Decode(noisy);
        }
    }

    [Fact]
    public void Same_room_heard_on_two_addresses_is_listed_once_then_expires()
    {
        var list = new LanRoomList();
        list.Heard(Sample, "192.168.0.5", 0);
        list.Heard(Sample with { Humans = 7 }, "10.0.0.5", 1);
        Assert.Equal([(Sample, "192.168.0.5")], list.Rooms);
        list.Heard(Sample with { Humans = 4 }, "192.168.0.5", 2);
        Assert.Equal(4, list.Rooms.Single().Beacon.Humans);
        list.Expire(5);
        Assert.Single(list.Rooms);
        list.Expire(6);
        Assert.Empty(list.Rooms);
    }

    [Fact]
    public void Friends_follow_whoever_reopens_the_room()
    {
        LobbyInfo room = new([new("房主", 0, false), new("我", 0, false), new("阿明2", 0, false)], 0, 0, "1234", new(null, BotLevel.Normal, 300), 0, 1, false, false);
        var heirs = Succession.Of(room, true)!;
        LanBeacon From(string name, bool open = true) => Sample with { Host = name, CanJoin = open };
        Assert.Null(heirs.Find([(From("路人"), "a"), (From("阿"), "b"), (From("我"), "c"), (From("阿明", false), "d")]));
        Assert.Equal("e", heirs.Find([(From("路人"), "a"), (From("阿明"), "e")])!.Value.Address);
        // 原本的房主又開了也跟
        Assert.Equal("f", heirs.Find([(From("房主"), "f")])!.Value.Address);
        // 只是我斷線時不跟原本的房主，那間房由重連處理
        Assert.Null(Succession.Of(room, false)!.Find([(From("房主"), "f")]));
        Assert.Equal("e", Succession.Of(room, false)!.Find([(From("阿明"), "e")])!.Value.Address);
        // 房主叫「阿明」、另一人是重名的「阿明2」時，只是我斷線就聽到的「阿明」是原本的房主，不跟
        LobbyInfo same = room with { Seats = [new("阿明", 0, false), new("我", 0, false), new("阿明2", 0, false)] };
        Assert.Null(Succession.Of(same, false)!.Find([(From("阿明"), "g")]));
        Assert.Equal("g", Succession.Of(same, true)!.Find([(From("阿明"), "g")])!.Value.Address);
        // 房主以外座位最前面的先接手，其他人依序多等
        Assert.Equal((0, "我"), (heirs.Turn, heirs.First));
        Assert.Equal((1, "我"), (Succession.Of(room with { LocalSeat = 2 }, true)!.Turn, heirs.First));
        var later = Succession.Of(room with { HostSeat = 2, LocalSeat = 1 }, true)!;
        Assert.Equal((1, "房主"), (later.Turn, later.First));
        // 只剩自己時沒有人會跟來；自己就是房主也不必接手
        Assert.Null(Succession.Of(room with { Seats = room.Seats[..2] }, true));
        Assert.Null(Succession.Of(room with { LocalSeat = 0 }, true));
        Assert.Null(Succession.Of(null, true));
    }

    [Fact]
    public void Friends_follow_an_heir_whose_name_ends_in_a_digit()
    {
        // 預設名字以數字結尾，重名時房裡寫成「錦鯉17-2」，公告上是「錦鯉17」
        LobbyInfo room = new([new("房主", 0, false), new("我", 0, false), new("錦鯉17-2", 0, false)], 0, 0, "1234", new(null, BotLevel.Normal, 300), 0, 1, false, false);
        var heirs = Succession.Of(room, true)!;
        LanBeacon From(string name) => Sample with { Host = name, CanJoin = true };
        Assert.Equal("a", heirs.Find([(From("錦鯉17"), "a")])!.Value.Address);
        Assert.Null(heirs.Find([(From("錦鯉1"), "b"), (From("錦鯉"), "c")]));
        // 沒有重名時房裡就是「錦鯉17」，別人開的「錦鯉1」不是他
        var alone = Succession.Of(room with { Seats = [.. room.Seats[..2], new("錦鯉17", 0, false)] }, true)!;
        Assert.Null(alone.Find([(From("錦鯉1"), "b")]));
        Assert.Equal("a", alone.Find([(From("錦鯉1"), "b"), (From("錦鯉17"), "a")])!.Value.Address);
    }

    [Fact]
    public void A_room_of_another_version_is_mentioned_until_it_goes_quiet()
    {
        byte[] other = Sample.Encode();
        Assert.Equal(Wire.Version, LanBeacon.VersionOf(other));
        // 別的版本連內容的寫法都可能不同
        other = [.. other[..8], (byte)(Wire.Version + 1), 1, 2, 3];
        Assert.Equal(Wire.Version + 1, LanBeacon.VersionOf(other)!.Value);
        Assert.Null(LanBeacon.VersionOf(other[..8]));
        Assert.Null(LanBeacon.VersionOf(new byte[20]));

        var list = new LanRoomList();
        Assert.Null(list.Foreign);
        list.HeardForeign(9, 0);
        list.Expire(3);
        Assert.Equal((byte)9, list.Foreign);
        Assert.Empty(list.Rooms);
        list.Expire(4);
        Assert.Null(list.Foreign);
        // 一新一舊輪流聽到時，留著新的；新的不見了才換成舊的
        list.HeardForeign(9, 10);
        list.HeardForeign(5, 10.5);
        Assert.Equal((byte)9, list.Foreign);
        list.HeardForeign(5, 14);
        Assert.Equal((byte)5, list.Foreign);
    }

    [Fact]
    public void A_flood_of_fake_rooms_cannot_grow_the_list()
    {
        var list = new LanRoomList();
        for (ulong i = 0; i < 100; i++) list.Heard(Sample with { Id = i }, "192.168.0.9", 0);
        Assert.Equal(LanRoomList.MaxRooms, list.Rooms.Count());
    }
}
