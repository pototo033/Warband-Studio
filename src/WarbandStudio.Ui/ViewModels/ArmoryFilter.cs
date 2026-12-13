using WarbandStudio.Ui.Services;

namespace WarbandStudio.Ui.ViewModels;

public enum ArmorySort { Tier, Caste, Cost, Name }

public sealed record ArmoryFilter(string Caste = "", int[]? Tiers = null, UnitSourceLayer? Source = null,
    bool? InTree = null, bool RoROnly = false, bool ShowCharacters = false, string Search = "",
    ArmorySort Sort = ArmorySort.Tier)
{
    public static readonly (string Key, string Label)[] Classes = [
        ("", "全部"), ("melee_inf", "近战步兵"), ("missile_inf", "远程步兵"), ("melee_cav", "近战骑兵"),
        ("missile_cav", "远程骑兵"), ("chariot", "战车/机器"), ("monster", "怪兽/巨兽"), ("artillery", "炮兵"), ("other", "其他")
    ];

    public UnitCard[] Apply(IEnumerable<UnitCard> cards, out int[] counts)
    {
        counts = new int[Classes.Length];
        var query = Search.Trim();
        var result = new List<UnitCard>();
        foreach (var card in cards)
        {
            if ((!ShowCharacters && card.IsCharacter) || (RoROnly && !card.IsRoR)
                || (InTree.HasValue && card.InTree != InTree)
                || (Source.HasValue && card.SourceLayer != Source)
                || (Tiers is { Length: > 0 } && !Tiers.Contains(card.Tier))) continue;
            if (query.Length > 0 && !card.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                && !card.Key.Contains(query, StringComparison.OrdinalIgnoreCase)
                && !card.SourcePackName.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            var index = ClassIndex(card);
            counts[0]++;
            counts[index]++;
            if (Caste.Length == 0 || Classes[index].Key == Caste) result.Add(card);
        }
        Func<UnitCard, int> primary = Sort switch {
            ArmorySort.Caste => ClassIndex, ArmorySort.Cost => c => c.RecruitmentCost,
            ArmorySort.Name => _ => 0, _ => c => c.Tier > 0 ? c.Tier : int.MaxValue
        };
        return result.OrderBy(primary).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(c => c.Key, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static int ClassIndex(UnitCard card)
    {
        for (int i = 1; i < Classes.Length; ++i)
            if (Classes[i].Key == card.CasteGroup) return i;
        return Classes.Length - 1;
    }
}
