using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;

namespace Prices.Api.Controllers;

public sealed class SessionController(IConfiguration configuration) : Controller
{
    [HttpPost("/session/login"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Login([FromForm] string? username, [FromForm] string? password)
    {
        var role = username switch
        {
            "admin" when password == (configuration["Demo:AdminPassword"] ?? "admin-demo") => "Administrator",
            "analyst" when password == (configuration["Demo:AnalystPassword"] ?? "analyst-demo") => "Analyst",
            _ => null
        };
        if (role is null) return Redirect("/login?error=1");

        var identity = new ClaimsIdentity(
            [new(ClaimTypes.Name, username!), new(ClaimTypes.Role, role)],
            CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(new ClaimsPrincipal(identity));
        return Redirect("/");
    }

    [HttpPost("/session/logout"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync();
        return Redirect("/login");
    }
}
