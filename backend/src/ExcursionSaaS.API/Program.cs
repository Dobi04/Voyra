using ExcursionSaaS.Application.Interfaces.Communication;
using ExcursionSaaS.API.Extensions;
using ExcursionSaaS.API.Services;
using ExcursionSaaS.Application;
using ExcursionSaaS.Application.Interfaces;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Infrastructure;
using ExcursionSaaS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.FileProviders;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;

#region Builder Setup
var builder = WebApplication.CreateBuilder(args);

var uploadsRoot = builder.Configuration["Uploads:Path"]
    ?? Path.Combine(builder.Environment.ContentRootPath, "uploads");
builder.Configuration["Uploads:Path"] = uploadsRoot;
Directory.CreateDirectory(uploadsRoot);

var knownProxyAddresses = builder.Configuration.GetSection("ForwardedHeaders:KnownProxies")
    .Get<string[]>()?
    .Where(address => !string.IsNullOrWhiteSpace(address))
    .Select(address => address.Trim())
    .ToArray() ?? [];
var knownProxyNetworks = builder.Configuration.GetSection("ForwardedHeaders:KnownNetworks")
    .Get<string[]>()?
    .Where(network => !string.IsNullOrWhiteSpace(network))
    .Select(network => network.Trim())
    .ToArray() ?? [];
var forwardedHeadersEnabled = knownProxyAddresses.Length > 0 || knownProxyNetworks.Length > 0;

if (forwardedHeadersEnabled)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();

        foreach (var address in knownProxyAddresses)
            options.KnownProxies.Add(IPAddress.Parse(address));

        foreach (var network in knownProxyNetworks)
            options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
    });
}

builder.Services.AddControllers();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new() { Title = "ExcursionSaaS API", Version = "v1" });

    var jwtScheme = new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Enter JWT token (without 'Bearer ' prefix, its adding automaticly)."
    };
    options.AddSecurityDefinition("Bearer", jwtScheme);
    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = []
    });
});

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>();
if (allowedOrigins is null || allowedOrigins.Length == 0)
    allowedOrigins = ["http://localhost:5173"];

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});
#endregion

#region JWT Configuration
var jwtKey = builder.Configuration["Jwt:Key"]
    ?? throw new InvalidOperationException("Jwt:Key is not configured.");
if (Encoding.UTF8.GetByteCount(jwtKey) < 32)
    throw new InvalidOperationException("Jwt:Key must be at least 32 bytes long.");

var jwtIssuer = builder.Configuration["Jwt:Issuer"]
    ?? throw new InvalidOperationException("Jwt:Issuer is not configured.");
var jwtAudience = builder.Configuration["Jwt:Audience"]
    ?? throw new InvalidOperationException("Jwt:Audience is not configured.");
#endregion

#region Authentication and Authorization
builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = jwtIssuer,
        ValidAudience = jwtAudience,
        ClockSkew = TimeSpan.FromMinutes(1),
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey))
    };
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            if(context.Request.Cookies.TryGetValue(AuthCookies.Session, out var token))
            {
                context.Token = token;
            }
            return Task.CompletedTask;
        },
        // The signature proves who issued the token. This checks what has changed in the database since.
        OnTokenValidated = async context =>
        {
            var validator = context.HttpContext.RequestServices.GetRequiredService<ISessionValidator>();
            var session = await validator.ValidateAsync(
                context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier),
                context.Principal?.FindFirstValue(ISessionValidator.VersionClaim));
            if (session == null)
            {
                context.Fail("The session is no longer valid.");
                return;
            }

            // The role in the token can be out of date, and permissions must not outlive it.
            var identity = (ClaimsIdentity)context.Principal!.Identity!;
            foreach (var claim in identity.FindAll(ClaimTypes.Role).ToList())
                identity.RemoveClaim(claim);
            identity.AddClaim(new Claim(ClaimTypes.Role, session.Role.ToString()));
            context.HttpContext.Features.Set(session);
        }
    };
});

builder.Services.AddAuthorization();
#endregion

#region Rate Limiting
builder.Services.AddSingleton<LogoUploadLimitFilter>();
builder.Services.AddSingleton<RoleChangeLimitFilter>();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", httpContext =>
    {
        var partitionKey = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });

    options.AddPolicy("api", httpContext =>
    {
        var partitionKey = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 100,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });
});
#endregion

#region App Pipeline
var app = builder.Build();

// Stops the start without a valid Mfa:EncryptionKey. Migrations only build the application, so they do not need the key.
_ = app.Services.GetRequiredService<ISecretProtector>();
// The same for a partial Google configuration.
_ = app.Services.GetRequiredService<IGoogleIdentityProvider>();
// And for a wrong App:PublicUrl, which would otherwise appear only in emails.
_ = app.Services.GetRequiredService<IAppLinks>();

if (forwardedHeadersEnabled)
    app.UseForwardedHeaders();

app.UseExceptionHandler();

// Test accounts must never exist outside local development.
if (app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("Seed:Enabled"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<DevelopmentDataSeeder>()
        .SeedAsync(app.Configuration["Seed:Password"], app.Configuration["Seed:MfaKey"]);
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseCors("AllowFrontend");
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(uploadsRoot),
    RequestPath = "/api/uploads",
    OnPrepareResponse = context =>
        context.Context.Response.Headers["X-Content-Type-Options"] = "nosniff"
});
// Before authentication, so requests over the limit per IP address never reach the database.
app.UseRateLimiter();

app.UseAuthentication();
app.UseMfaSetupGate();
app.UseAuthorization();

app.MapControllers();
app.Run();
#endregion