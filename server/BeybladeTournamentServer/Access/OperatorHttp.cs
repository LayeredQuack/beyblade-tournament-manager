namespace BeybladeTournamentServer.Access;

public static class OperatorHttp
{
    public const string TokenHeader = "X-Operator-Token";

    /// <summary>Refuses HTTP requests that do not carry the token of a logged-in operator.</summary>
    public static RouteHandlerBuilder RequireOperator(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var access = context.HttpContext.RequestServices.GetRequiredService<OperatorAccess>();
            return access.FindOperator(context.HttpContext.Request.Headers[TokenHeader]) is null
                ? Results.Json(
                    new { message = "Log in as the operator to do this." },
                    statusCode: StatusCodes.Status401Unauthorized)
                : await next(context);
        });
}
