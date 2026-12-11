using System.ComponentModel;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using ProductsApi.Approvals;
using ProductsApi.Data;
using ProductsApi.Models;

namespace ProductsApi.Tools;

[McpServerToolType]
public class ChangeRequestTools(ChangeRequestService changes, AppDbContext db)
{
    [McpServerTool, Description("Propose a new price for a product. This does NOT change the price. " +
        "It files a request that a human admin must approve.")]
    public async Task<string> ProposePriceChange(
        RequestContext<CallToolRequestParams> context,
        int productId,
        [Description("The new price")] decimal newPrice,
        [Description("Why the price should change")] string reason)
    {
        try
        {
            var product = await changes.CheckAsync(productId, newPrice, reason);

            // Ask the person at the AI client to confirm. A nice extra, not the lock:
            // a client can answer this by itself. The admin approval is the lock.
            if (context.Server.IsMrtrSupported)
            {
                if (context.Params!.InputResponses?.TryGetValue("confirm", out var answer) is not true)
                    throw new InputRequiredException(new Dictionary<string, InputRequest>
                    {
                        ["confirm"] = InputRequest.ForElicitation(new ElicitRequestParams
                        {
                            Message = $"File a request to change {product.Name} from {product.Price} to {newPrice:0.00}?",
                            RequestedSchema = new()
                            {
                                Properties = new Dictionary<string, ElicitRequestParams.PrimitiveSchemaDefinition>
                                {
                                    ["file"] = new ElicitRequestParams.BooleanSchema { Description = "File this request" }
                                }
                            }
                        })
                    }, requestState: null);

                var result = answer.Deserialize(InputResponse.ElicitResultJsonTypeInfo);
                if (result?.Action != "accept" || result.Content?["file"].GetBoolean() != true)
                    return "Not filed: the user did not confirm.";
            }

            var me = context.User!.FindFirstValue(ClaimTypes.Email)!;
            var request = await changes.ProposeAsync(productId, newPrice, reason, me);
            return $"Request {request.Id} filed and Pending. The price is still {request.OldPrice}. " +
                   "A human admin must approve it before anything changes.";
        }
        catch (ArgumentException ex)
        {
            return ex.Message;
        }
    }

    [McpServerTool, Description("List the change requests you proposed, with their status.")]
    public async Task<List<ChangeRequest>> MyChangeRequests(RequestContext<CallToolRequestParams> context)
    {
        var me = context.User!.FindFirstValue(ClaimTypes.Email)!;
        return await db.ChangeRequests.AsNoTracking()
            .Where(c => c.ProposedBy == me)
            .OrderByDescending(c => c.Id)
            .Take(20)
            .ToListAsync();
    }
}
