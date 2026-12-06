using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using TechForge.Core;

namespace TechForge.Mobile;

public sealed partial class HubServer
{
    private void MapDeviceReferenceRoutes(WebApplication web)
    {
        void RequireReferenceAccess(HttpContext context)
        {
            var device = Device(context);
            if (!device.Approved || !sessions.Alive(device)) throw new HubAccessException(403, "Sessione catalogo scaduta o revocata.");
        }
        IDeviceReferenceCatalog Catalog() => deviceCatalog ?? throw new HubAccessException(503, "Catalogo pubblico non configurato sul Hub.");
        web.MapGet("/api/device-catalog/status", async (HttpContext context) =>
        {
            RequireReferenceAccess(context);
            var status = await Catalog().StatusAsync(context.RequestAborted);
            RequireReferenceAccess(context);
            return Results.Json(status);
        });
        web.MapGet("/api/device-catalog/search", async (string? text, string? manufacturer, string? kind, int? limit, HttpContext context) =>
        {
            RequireReferenceAccess(context);
            var catalog = Catalog();
            if (!(await catalog.StatusAsync(context.RequestAborted)).Available)
                throw new HubAccessException(503, "Catalogo pubblico non disponibile. La conversazione resta utilizzabile.");
            var result = await catalog.SearchAsync(new(text ?? "", manufacturer, kind, limit ?? 20), context.RequestAborted);
            RequireReferenceAccess(context);
            return Results.Json(result);
        });
        web.MapGet("/api/device-catalog/devices/{id:guid}", async (Guid id, HttpContext context) =>
        {
            RequireReferenceAccess(context);
            var catalog = Catalog();
            var record = await catalog.GetAsync(id, context.RequestAborted);
            if (record is null) throw new HubAccessException(404, "Modello non presente nel catalogo pubblico.");
            var sources = await catalog.SourcesAsync(id, context.RequestAborted);
            RequireReferenceAccess(context);
            return Results.Json(new { Record = record, Sources = sources });
        });
        web.MapPost("/api/device-catalog/documentation", async (ManufacturerDocumentRequest request, HttpContext context) =>
        {
            RequireReferenceAccess(context);
            if (documentation is null) throw new HubAccessException(503, "Consultazione manuali non configurata sul Hub.");
            try
            {
                var result = await documentation.ReadAsync(request, context.RequestAborted);
                RequireReferenceAccess(context);
                return Results.Json(result);
            }
            catch (InvalidDataException ex) { throw new HubAccessException(422, ex.Message); }
            catch (HttpRequestException) { throw new HubAccessException(502, "Il produttore non ha fornito il manuale. Consultare la fonte nel browser; nessun tentativo automatico."); }
        });
    }
}
