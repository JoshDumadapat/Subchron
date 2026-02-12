using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;

var builder = WebApplication.CreateBuilder(args);

// Razor Pages routing + authorization conventions
builder.Services.AddRazorPages(options =>
{
    // PUBLIC
    options.Conventions.AllowAnonymousToFolder("/Landing");
    options.Conventions.AllowAnonymousToFolder("/Auth");
    options.Conventions.AllowAnonymousToPage("/Index");

    // PRIVATE AREAS
    options.Conventions.AuthorizeFolder("/SuperAdmin");
    options.Conventions.AuthorizeFolder("/App");     
    options.Conventions.AuthorizeFolder("/Employee");  
});

// Cookie auth
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Auth/Login";
        options.LogoutPath = "/Auth/Logout";
        options.AccessDeniedPath = "/Auth/AccessDenied";

        options.SlidingExpiration = true;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);

        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    })

    .AddGoogle("Google", options =>
    {
       options.ClientId = builder.Configuration["GoogleAuth:ClientId"] ?? "";
       options.ClientSecret = builder.Configuration["GoogleAuth:ClientSecret"] ?? "";
       options.SaveTokens = true;
    });


// Authorization policies (use these on pages/modules)
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("SuperAdminOnly", p => p.RequireRole("SuperAdmin"));

    // Backoffice roles
    options.AddPolicy("Backoffice", p => p.RequireRole("OrgAdmin", "HR", "Manager"));
    options.AddPolicy("OrgAdminOnly", p => p.RequireRole("OrgAdmin"));
    options.AddPolicy("HROnly", p => p.RequireRole("HR"));
    options.AddPolicy("ManagerOnly", p => p.RequireRole("Manager"));
    options.AddPolicy("Approvers", p => p.RequireRole("OrgAdmin", "HR", "Manager"));

    // Employee portal
    options.AddPolicy("EmployeeOnly", p => p.RequireRole("Employee"));
});

// Named HttpClient to call API
builder.Services.AddHttpClient("Subchron.API", client =>
{
    var api = builder.Configuration["ApiBaseUrl"];
    if (!string.IsNullOrWhiteSpace(api))
        client.BaseAddress = new Uri(api);
});

var app = builder.Build();

// Pipeline
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

// Apply no-cache headers to ALL dynamic pages (not static files)
// This prevents browser back button from showing cached protected pages after logout
app.Use(async (ctx, next) =>
{
    // Skip static files
    var path = ctx.Request.Path.Value ?? "";
    if (path.StartsWith("/css") || path.StartsWith("/js") || path.StartsWith("/images") || 
        path.StartsWith("/lib") || path.Contains("."))
    {
        await next();
        return;
    }

 // Set no-cache headers before the response starts
  ctx.Response.OnStarting(() =>
    {
 if (!ctx.Response.Headers.ContainsKey("Cache-Control"))
    {
     ctx.Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate, max-age=0";
            ctx.Response.Headers["Pragma"] = "no-cache";
        ctx.Response.Headers["Expires"] = "0";
        }
 return Task.CompletedTask;
    });

  await next();
});

// Redirect logged-in users away from public pages (Landing/Auth/Index)
app.Use(async (ctx, next) =>
{
    // Only redirect on GET navigations, never on POST/API calls
    if (!HttpMethods.IsGet(ctx.Request.Method))
    {
     await next();
        return;
}

    var path = (ctx.Request.Path.Value ?? "").ToLowerInvariant();
    var isAuth = ctx.User?.Identity?.IsAuthenticated == true;

    // Don't redirect from logout page
    if (path.Contains("/auth/logout"))
    {
        await next();
        return;
}

    bool isPublicArea =
        path == "/" ||
        path.StartsWith("/index") ||
        path.StartsWith("/landing") ||
        path.StartsWith("/auth");

    if (isAuth && isPublicArea)
    {
        var role = ctx.User.FindFirst(ClaimTypes.Role)?.Value
       ?? ctx.User.FindFirst("role")?.Value
           ?? "";

      var dest = role switch
      {
            "SuperAdmin" => "/SuperAdmin/Dashboard",
            "Employee" => "/Employee/Dashboard",
      "OrgAdmin" => "/App/Dashboard",
        "HR" => "/App/Dashboard",
            "Manager" => "/App/Dashboard",
       _ => "/App/Dashboard"
};

        if (!path.StartsWith(dest.ToLowerInvariant()))
        {
            ctx.Response.Redirect(dest);
   return;
        }
    }

    await next();
});

app.MapRazorPages();

app.Run();
