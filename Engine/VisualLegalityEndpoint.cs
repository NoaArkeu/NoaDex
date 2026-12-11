namespace PkGenerator.Engine;
public static class VisualLegalityEndpoint
{
    public static void MapVisualLegality(this WebApplication app)
    {
        app.MapPost("/api/legality/check", async (VisualLegalityRequest request, HttpContext context) =>
        {
            var result = await VisualLegalityChecker.CheckAsync(request,context.RequestAborted);
            return Results.Json(result,statusCode: result.StatusCode);
        });
        app.MapPost("/api/visual/options", async (VisualOptionsRequest request, HttpContext context) =>
        {
            var result = await VisualEditorOptions.GetAsync(request,context.RequestAborted);
            return Results.Json(result,statusCode: result.StatusCode);
        });
    }
}
