using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient("usaspending", client =>
{
    client.BaseAddress = new Uri("https://api.usaspending.gov/api/v2/");
    client.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddHttpClient("gemini", client =>
{
    client.BaseAddress = new Uri("https://generativelanguage.googleapis.com/v1beta/");
    client.Timeout = TimeSpan.FromSeconds(30);
});
// Rate limits. The summarize endpoint spends Gemini quota on the owner's key, so it gets a
// per-visitor limit and a hard daily cap for the whole site. The USAspending endpoints are
// free but still get a per-visitor limit so the app can't be used to hammer that API.
var summarizePerVisitorPerMinute = builder.Configuration.GetValue("RateLimits:SummarizePerVisitorPerMinute", 5);
var summarizePerDay = builder.Configuration.GetValue("RateLimits:SummarizePerDay", 200);
var apiPerVisitorPerMinute = builder.Configuration.GetValue("RateLimits:ApiPerVisitorPerMinute", 60);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.ContentType = "text/plain";
        await context.HttpContext.Response.WriteAsync(
            "Too many requests. Please wait a minute and try again.", cancellationToken);
    };

    options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
        // per visitor, for every /grants call
        PartitionedRateLimiter.Create<HttpContext, string>(context =>
        {
            if (!context.Request.Path.StartsWithSegments("/grants"))
            {
                return RateLimitPartition.GetNoLimiter("other");
            }
            var visitor = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            var isSummarize = context.Request.Path.StartsWithSegments("/grants/summarize");
            return RateLimitPartition.GetFixedWindowLimiter(
                (isSummarize ? "summarize:" : "api:") + visitor,
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = isSummarize ? summarizePerVisitorPerMinute : apiPerVisitorPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                });
        }),
        // site-wide daily cap on Gemini calls, no matter how many visitors there are
        PartitionedRateLimiter.Create<HttpContext, string>(context =>
            context.Request.Path.StartsWithSegments("/grants/summarize")
                ? RateLimitPartition.GetFixedWindowLimiter("summarize:daily", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = summarizePerDay,
                    Window = TimeSpan.FromDays(1),
                    QueueLimit = 0
                })
                : RateLimitPartition.GetNoLimiter("other")));
});

// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseDefaultFiles();
app.MapStaticAssets();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.UseRateLimiter();

app.UseAuthorization();

app.MapControllers();

app.MapFallbackToFile("/index.html");

app.Run();
