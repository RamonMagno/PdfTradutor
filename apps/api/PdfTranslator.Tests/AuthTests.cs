using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using PdfTranslator.Api;
using PdfTranslator.Api.Endpoints;

namespace PdfTranslator.Tests;

public class AuthTests
{
    static HttpContext Request(string method, bool authenticated, string? csrfHeader = null, string? authorization = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        if (authenticated)
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "usuario-a")], "Cookies"));
        }
        if (csrfHeader is not null)
        {
            context.Request.Headers[AuthSetup.CsrfHeader] = csrfHeader;
        }
        if (authorization is not null)
        {
            context.Request.Headers.Authorization = authorization;
        }
        return context;
    }

    [Fact]
    public void Cookie_post_without_csrf_header_is_rejected()
    {
        Assert.True(AuthSetup.IsMissingCsrfHeader(Request("POST", authenticated: true)));
    }

    [Fact]
    public void Cookie_post_with_csrf_header_passes()
    {
        Assert.False(AuthSetup.IsMissingCsrfHeader(Request("POST", authenticated: true, csrfHeader: "1")));
    }

    [Fact]
    public void Csrf_header_with_other_value_is_rejected()
    {
        Assert.True(AuthSetup.IsMissingCsrfHeader(Request("DELETE", authenticated: true, csrfHeader: "0")));
    }

    [Fact]
    public void Get_does_not_need_csrf_header()
    {
        Assert.False(AuthSetup.IsMissingCsrfHeader(Request("GET", authenticated: true)));
    }

    [Fact]
    public void Bearer_post_does_not_need_csrf_header()
    {
        Assert.False(AuthSetup.IsMissingCsrfHeader(Request("POST", authenticated: true, authorization: "Bearer abc")));
    }

    [Fact]
    public void Anonymous_post_is_left_to_authorization()
    {
        Assert.False(AuthSetup.IsMissingCsrfHeader(Request("POST", authenticated: false)));
    }

    [Theory]
    [InlineData("/traducoes?busca=x", "/traducoes?busca=x")]
    [InlineData("/", "/")]
    [InlineData(null, "/")]
    [InlineData("", "/")]
    [InlineData("https://evil.example/", "/")]
    [InlineData("//evil.example/", "/")]
    [InlineData("/\\evil.example/", "/")]
    [InlineData("/\t/evil.example/", "/")]
    [InlineData("traducoes", "/")]
    public void Login_return_url_stays_on_this_site(string? returnUrl, string expected)
    {
        Assert.Equal(expected, AuthEndpoints.LocalUrlOrHome(returnUrl));
    }
}
