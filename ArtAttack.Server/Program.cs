using System.Text;
using ArtAttack.Server.Data;
using ArtAttack.Server.Data.Entities;
using ArtAttack.Server.Endpoints;
using ArtAttack.Server.Hubs;
using ArtAttack.Server.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// Database: Supabase PostgreSQL via EF Core + Npgsql
var connectionString = builder.Configuration.GetConnectionString("Supabase")
    ?? throw new InvalidOperationException("ConnectionStrings:Supabase is missing.");

builder.Services.AddDbContext<ArtAttackDbContext>(options =>
    options.UseNpgsql(connectionString, npgsql =>
    {
        npgsql.EnableRetryOnFailure(3);
    }));

// Auth & JWT
var jwtSecret = builder.Configuration["Jwt:Secret"] ?? "ArtAttack-Default-Dev-Secret-Key-AtLeast32Chars!";
var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? "ArtAttack";
var jwtAudience = builder.Configuration["Jwt:Audience"] ?? "ArtAttackClient";

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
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
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret))
        };

        // Support JWT auth over SignalR WebSockets
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                var path = context.HttpContext.Request.Path;
                if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs/game"))
                {
                    context.Token = accessToken;
                }
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddSignalR(options =>
{
    options.MaximumReceiveMessageSize = 1024 * 1024; // 1 MB for dense strokes
});

builder.Services.AddSingleton<PasswordHasher<AppUser>>();
builder.Services.AddSingleton<JwtTokenService>();
builder.Services.AddSingleton<RoomManagerService>();
builder.Services.AddHostedService<GameTimerService>();

var app = builder.Build();

// Initialize Supabase tables and seed categories/themes on startup
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ArtAttackDbContext>();
    await DatabaseSeeder.InitializeAsync(db);
}

if (app.Environment.IsDevelopment())
{
    app.UseWebAssemblyDebugging();
}

app.UseBlazorFrameworkFiles();
app.UseStaticFiles();

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapArtAttackApis();
app.MapHub<GameHub>("/hubs/game");
app.MapFallbackToFile("index.html");

app.Run();
