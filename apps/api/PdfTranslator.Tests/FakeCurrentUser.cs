using PdfTranslator.Application.Abstractions;

namespace PdfTranslator.Tests;

/// <summary>Usuário logado nos testes; trocar o Id simula outro usuário usando o mesmo serviço.</summary>
class FakeCurrentUser(string id = "usuario-a") : ICurrentUser
{
    public string Id { get; set; } = id;
}
