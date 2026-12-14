namespace PdfTranslator.Application.Abstractions;

/// <summary>O usuário da requisição atual. Só os casos de uso disparados pelo usuário leem; o worker usa o dono da tradução.</summary>
public interface ICurrentUser
{
    /// <summary>O `sub` do usuário no provedor de identidade; é o valor gravado em OwnerId.</summary>
    string Id { get; }
}
