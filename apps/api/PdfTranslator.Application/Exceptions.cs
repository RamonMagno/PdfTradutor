namespace PdfTranslator.Application;

/// <summary>Entrada do cliente inválida (vira HTTP 400).</summary>
public class InvalidInputException(string message) : Exception(message);

/// <summary>Recurso inexistente (vira HTTP 404).</summary>
public class NotFoundException(string message) : Exception(message);

/// <summary>Outro processo alterou o mesmo registro ao mesmo tempo; quem recebe decide se tenta de novo.</summary>
public class ConcurrencyConflictException(Exception inner) : Exception("Registro alterado por outro processo.", inner);
