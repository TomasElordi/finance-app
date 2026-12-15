using System.ComponentModel;
using api.Infrastructure;
using api.Services;
using ModelContextProtocol.Server;
using static api.Mcp.McpErrors;

namespace api.Mcp;

// The one-time move of the investments history from CCL to MEP dollars. Kept apart from
// InvestmentTools because it needs the dollar history provider.
[McpServerToolType]
public class InvestmentRateTools(IInvestmentRateService service, IHttpContextAccessor httpContextAccessor)
{
    private Guid CurrentUserId =>
        httpContextAccessor.HttpContext?.User.GetUserId() ?? throw new UnauthorizedAccessException();

    [McpServerTool(Name = "rebase_investments_to_mep")]
    [Description("""
        One-time conversion of the investments history from the CCL dollar to the MEP (dólar bolsa), with the MEP of each date: trade rates and the PPC (exact, from the ARS prices), income paid in ARS, the portfolio history and today's rate. The initial position loaded before trades existed only has a USD cost, so it's scaled by CCL/MEP of its date (an estimate). Only needed when get_portfolio returns usesMepRate: false; a second run is rejected.
        Confirm with the user before running it: it rewrites the stored USD values.
        """)]
    public Task<object> RebaseInvestmentsToMep() =>
        Run(async () => (object)await service.RebaseToMepAsync(CurrentUserId));
}
