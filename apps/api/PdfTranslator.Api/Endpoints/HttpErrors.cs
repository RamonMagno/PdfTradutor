using Microsoft.AspNetCore.Diagnostics;
using PdfTranslator.Application;
using PdfTranslator.Domain;

namespace PdfTranslator.Api.Endpoints;

/// <summary>
/// Converte as exceções das camadas internas em respostas HTTP.
/// O corpo é a mensagem em texto JSON, que o front mostra ao usuário.
/// </summary>
public static class HttpErrors
{
    const string ConcurrencyMessage = "A tradução foi alterada ao mesmo tempo por outro processo. Tente de novo.";

    public static void Handle(IApplicationBuilder app) => app.Run(async httpContext =>
    {
        var exception = httpContext.Features.Get<IExceptionHandlerFeature>()?.Error;
        var (statusCode, message) = ToResponse(exception);

        httpContext.Response.StatusCode = statusCode;
        await httpContext.Response.WriteAsJsonAsync(message);
    });

    static (int StatusCode, string Message) ToResponse(Exception? exception) => exception switch
    {
        InvalidInputException invalidInput => (StatusCodes.Status400BadRequest, invalidInput.Message),
        NotFoundException notFound => (StatusCodes.Status404NotFound, notFound.Message),
        DomainException domainError => (StatusCodes.Status409Conflict, domainError.Message),
        ConcurrencyConflictException => (StatusCodes.Status409Conflict, ConcurrencyMessage),
        _ => (StatusCodes.Status500InternalServerError, "Erro interno."),
    };
}
