using System.Collections.Generic;
using Ironmantle.Services;
using Xunit;

namespace Ironmantle.Tests;

public class SavedGroupsTests
{
    [Fact]
    public void The_list_has_a_line_for_each_group_in_columns()
    {
        var groups = new SortedDictionary<string, List<string>>
        {
            ["all"] = ["Aldo", "Brin", "Cass"],
            ["hunters"] = ["Aldo", "Dorn"],
            ["resting"] = ["Dorn"]
        };

        Assert.Equal(
            [
                "  all      3/3  Aldo, Brin, Cass",
                "  hunters  1/2  Aldo (not playing: Dorn)",
                "  resting  0/1  (not playing: Dorn)"
            ],
            SavedGroups.Describe(groups, ["Cass", "aldo", "Brin"]));
    }

    [Fact]
    public void No_groups_give_no_lines() =>
        Assert.Empty(SavedGroups.Describe(new SortedDictionary<string, List<string>>(), ["Aldo"]));
}
