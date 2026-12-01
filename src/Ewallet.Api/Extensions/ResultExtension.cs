using Ewallet.Application.Common;
using Microsoft.AspNetCore.Mvc;

namespace Ewallet.Api.Extensions;

public static class ResultExtensions
{
	public static IActionResult ToActionResult<T>(this Result<T> result, ControllerBase controller, int successStatusCode = 200)
	{
		if (result.IsSuccess)
				return controller.StatusCode(successStatusCode, result.Value);

		var err = result.Error!;
		var status = err.Type switch
		{
				ErrorType.NotFound => StatusCodes.Status404NotFound,
				ErrorType.Conflict => StatusCodes.Status409Conflict,
				ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
				_ => StatusCodes.Status400BadRequest
		};

		var correlationId = controller.HttpContext.Items["CorrelationId"]?.ToString()
												?? controller.HttpContext.TraceIdentifier;

		return controller.StatusCode(status, new
		{
				status,
				errorCode = err.Code,
				error = err.Message,
				correlationId
		});
	}
}