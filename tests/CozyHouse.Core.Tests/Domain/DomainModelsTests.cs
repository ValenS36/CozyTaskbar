using CozyHouse.Core.Domain;
using CozyHouse.Core.Domain.Social;
using Xunit;

namespace CozyHouse.Core.Tests.Domain;

public class DomainModelsTests
{
    [Theory]
    [InlineData(RoomId.Kitchen, "kitchen", "Dapur")]
    [InlineData(RoomId.Living, "living", "Ruang Utama")]
    [InlineData(RoomId.Bedroom, "bedroom", "Kamar")]
    [InlineData(RoomId.Garden, "garden", "Taman")]
    public void RoomId_RoundTripsDbKeyAndDisplayName(RoomId room, string key, string label)
    {
        Assert.Equal(key, room.ToDbKey());
        Assert.Equal(room, RoomIdExtensions.FromDbKey(key));
        Assert.Equal(label, room.ToDisplayName());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("attic")]
    public void FromDbKey_UnknownValue_FallsBackToBedroom(string? raw)
    {
        Assert.Equal(RoomId.Bedroom, RoomIdExtensions.FromDbKey(raw));
    }

    [Fact]
    public async Task OfflineSocialSyncService_ReturnsOfflineDefaults()
    {
        ISocialSyncService service = new OfflineSocialSyncService();
        Assert.Null(await service.FetchFriendRoomAsync("FRIEND-123"));
        Assert.False(await service.SendVisitAsync("FRIEND-123", "starter"));
    }

    [Theory]
    [InlineData(10, 20, true)]
    [InlineData(24.99, 39.99, true)]
    [InlineData(9.99, 20, false)]
    [InlineData(10, 19.99, false)]
    [InlineData(25, 20, false)]
    [InlineData(10, 40, false)]
    public void VirtualRect_Contains_UsesHalfOpenBounds(double vx, double vy, bool expected)
    {
        var rect = new VirtualRect(10, 20, 15, 20);
        Assert.Equal(expected, rect.Contains(vx, vy));
    }
}
