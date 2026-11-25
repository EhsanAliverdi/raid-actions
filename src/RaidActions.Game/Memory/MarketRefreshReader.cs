namespace RaidActions.Game.Memory;

/// <summary>
/// The Market's last refresh time (read-only): AppModel._userWrapper (Core's offsets) -> UserWrapper.MagicShop (0x58, manual) -> MagicShopWrapperReadOnly.MagicShopData
/// (0x20, manual) -> UserMagicShopData.LastRefreshTime (0x28, manual, a .NET DateTime). The game's own MarketContext.TimeToRefresh counts to this plus the static
/// refresh period (3600 s). Null when the account has no Market data yet.
/// </summary>
public sealed class MarketRefreshReader(IGameObjects g)
{
    private const string AppModel = "Client.Model.AppModel";
    private const string UserWrapper = "Client.Model.Guard.UserWrapper";
    private const string Wrapper = "Client.Model.Gameplay.MagicShop.MagicShopWrapperReadOnly";
    private const string Data = "SharedModel.Meta.MagicShop.UserMagicShopData";

    public DateTime? Read()
    {
        var app = g.Root("AppModel", AppModel);
        var user = g.Ref(app, AppModel, "_userWrapper");
        if (user == 0) throw new UiReadException("AppModel._userWrapper is null.");
        var wrapper = g.Ref(user, UserWrapper, "MagicShop");
        if (wrapper == 0) return null;
        var data = g.Ref(wrapper, Wrapper, "MagicShopData");
        if (data == 0) return null;
        return FromDotNetDateData(g.Long(data, Data, "LastRefreshTime"));
    }

    /// <summary>A .NET DateTime's raw value (ticks in the low 62 bits, the kind in the top two) as UTC; null for the default value (never refreshed) or an impossible one.</summary>
    public static DateTime? FromDotNetDateData(long dateData)
    {
        var ticks = dateData & 0x3FFFFFFFFFFFFFFF;
        if (ticks <= 0 || ticks > DateTime.MaxValue.Ticks) return null;
        var t = new DateTime(ticks, DateTimeKind.Utc);
        return t.Year < 2015 ? null : t;
    }
}
