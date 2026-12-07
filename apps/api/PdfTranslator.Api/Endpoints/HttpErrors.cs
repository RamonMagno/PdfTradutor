using Microsoft.AspNetCore.Diagnostics;
using PdfTranslator.Application;
using PdfTranslator.Domain;

namespace PdfTranslator.Api.Endpoints;

/// <summary>Converte as exceções das camadas internas em respostas HTTP. O corpo é a mensagem em texto JSON, que o front mostra ao usuário.</summary>
public static class HttpErrors
{
    public static void Handle(IApplicationBuilder app) => app.Run(async ctx =>
    {
        var (status, message) = ctx.Features.Get<IExceptionHandlerFeature>()?.Error switch
        {
            InvalidInputException e => (StatusCodes.Status400BadRequest, e.Message),
            NotFoundException e => (StatusCodes.Status404NotFound, e.Message),
            DomainException e => (StatusCodes.Status409Conflict, e.Message),
            ConcurrencyConflictException => (StatusCodes.Status409Conflict, "A tradução foi alterada ao mesmo tempo por outro processo. Tente de novo."),
            _ => (StatusCodes.Status500InternalServerError, "Erro interno."),
        };
        ctx.Response.StatusCode = status;
        await ctx.Response.WriteAsJsonAsync(message);
    });
}
