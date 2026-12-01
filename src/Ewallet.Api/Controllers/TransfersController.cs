using Ewallet.Api.Extensions;
using Ewallet.Application.Dtos.Transfers;
using Ewallet.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ewallet.Api.Controllers;

[ApiController]
[Route("api/transfers")]
[Authorize(Policy = "wallet.transact")]
public class TransfersController(ITransferService service, IWebHostEnvironment env) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] TransferRequest request, [FromQuery] bool simulateFailure, CancellationToken ct)
    {
        if (simulateFailure && !(env.IsDevelopment() || env.IsEnvironment("Testing")))
            return BadRequest(new { status = 400, error = "simulateFailure hanya tersedia di Development/Testing." });

        var result = await service.TransferAsync(request, simulateFailure, ct);
        return result.ToActionResult(this, StatusCodes.Status201Created);
    }
}
