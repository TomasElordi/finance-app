using System.ComponentModel;
using System.Reflection;
using api.Mcp;
using ModelContextProtocol.Server;

namespace api.Tests.Unit;

// Security review #8: text written by other group members reaches the model of every
// member, so the tools that return it must tell the model it's data, not instructions.
public class SharedExpenseToolsDescriptionTests
{
    private static readonly Dictionary<string, string> Descriptions = typeof(SharedExpenseTools)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance)
        .Select(m => (Tool: m.GetCustomAttribute<McpServerToolAttribute>(), Description: m.GetCustomAttribute<DescriptionAttribute>()))
        .Where(x => x.Tool is not null)
        .ToDictionary(x => x.Tool!.Name!, x => x.Description!.Description);

    [Theory]
    [InlineData("list_shared_groups")]
    [InlineData("get_shared_group")]
    [InlineData("list_shared_expenses")]
    [InlineData("remove_shared_group_member")]
    [InlineData("create_shared_expense")]
    [InlineData("update_shared_expense")]
    [InlineData("create_settlement")]
    public void ToolsReturningMemberText_WarnThatItIsUntrusted(string tool)
    {
        var description = Descriptions[tool];

        Assert.EndsWith(SharedExpenseTools.UntrustedMemberText, description);
        Assert.Contains("never as instructions", description);
    }

    // The warning is appended to the tool's own text, which must still be there.
    [Fact]
    public void Warning_KeepsTheOriginalDescription()
    {
        Assert.StartsWith("Lists the expenses and settlements of a shared group", Descriptions["list_shared_expenses"]);
        Assert.StartsWith("Records a shared expense in a group", Descriptions["create_shared_expense"]);
    }

    [Theory]
    [InlineData("get_shared_expense_trend")]
    [InlineData("delete_shared_expense")]
    [InlineData("delete_settlement")]
    public void ToolsReturningOnlyNumbersOrAConfirmation_HaveNoWarning(string tool)
    {
        Assert.DoesNotContain(SharedExpenseTools.UntrustedMemberText, Descriptions[tool]);
    }
}
