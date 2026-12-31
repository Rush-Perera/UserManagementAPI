using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;

var builder = WebApplication.CreateBuilder(args);
var token = builder.Configuration["API_TOKEN"];
if (string.IsNullOrWhiteSpace(token) || token.Length < 32)
    throw new InvalidOperationException("Set API_TOKEN to a random token of at least 32 characters.");
var secret = Encoding.UTF8.GetBytes(token);
var app = builder.Build();
var users = new UserStore();

app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (Exception ex) when (!context.Response.HasStarted)
    {
        app.Logger.LogError(ex, "Failed request {TraceId}", context.TraceIdentifier);
        context.Response.Clear();
        context.Response.StatusCode = 500;
        await context.Response.WriteAsJsonAsync(new { error = "Internal server error." });
    }
});

app.Use(async (context, next) =>
{
    var header = context.Request.Headers.Authorization.ToString();
    if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
        !CryptographicOperations.FixedTimeEquals(secret, Encoding.UTF8.GetBytes(header[7..])))
    {
        context.Response.Headers.WWWAuthenticate = "Bearer";
        context.Response.StatusCode = 401;
        Audit(context);
        await context.Response.WriteAsJsonAsync(new { error = "Unauthorized." });
        return;
    }
    await next();
});

app.Use(async (context, next) =>
{
    context.Response.OnCompleted(() => { Audit(context); return Task.CompletedTask; });
    await next();
});

void Audit(HttpContext context) => app.Logger.LogInformation(
    "Audit {Method} {Path} {Status}", context.Request.Method, context.Request.Path, context.Response.StatusCode);

app.UseStatusCodePages(async status =>
{
    var response = status.HttpContext.Response;
    await response.WriteAsJsonAsync(new { error = $"Request failed with status {response.StatusCode}." });
});

var routes = app.MapGroup("/users");
routes.MapGet("/", (int? after, int? limit) => users.List(after ?? 0, limit ?? 50));
routes.MapGet("/{id:int}", (int id) => users.Get(id));
routes.MapPost("/", (Input? input) => users.Save(null, input));
routes.MapPut("/{id:int}", (int id, Input? input) => users.Save(id, input));
routes.MapDelete("/{id:int}", (int id) => users.Delete(id));

if (app.Environment.IsEnvironment("Testing"))
    app.MapGet("/test/error", IResult () => throw new InvalidOperationException("Test exception"));

app.Run();

record Input(string? Name, string? Email);
record User(int Id, string Name, string Email);

sealed class UserStore
{
    private readonly object gate = new();
    private readonly SortedList<int, User> records = new();
    private readonly Dictionary<string, int> emails = new(StringComparer.OrdinalIgnoreCase);
    private int lastId;

    private static IResult Missing() => Results.NotFound(new { error = "User not found." });

    public IResult List(int after, int limit)
    {
        if (after < 0 || limit is < 1 or > 100)
            return Results.BadRequest(new { error = "Use after >= 0 and limit between 1 and 100." });
        lock (gate)
        {
            // Find the first ID above the cursor, including when a record has been deleted.
            int lo = 0, hi = records.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (records.Keys[mid] <= after) lo = mid + 1;
                else hi = mid;
            }
            return Results.Ok(records.Values.Skip(lo).Take(limit).ToArray());
        }
    }

    public IResult Get(int id)
    {
        lock (gate) return records.TryGetValue(id, out var user) ? Results.Ok(user) : Missing();
    }

    public IResult Save(int? id, Input? input)
    {
        var name = input?.Name?.Trim();
        var email = input?.Email?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 100 || name.Any(char.IsControl) ||
            string.IsNullOrEmpty(email) || email.Length > 254 || email.Any(char.IsWhiteSpace) ||
            !new EmailAddressAttribute().IsValid(email))
            return Results.BadRequest(new { error = "Provide a name (1–100 characters) and valid email." });

        lock (gate)
        {
            if (id.HasValue && !records.ContainsKey(id.Value)) return Missing();
            if (emails.TryGetValue(email, out int owner) && owner != id)
                return Results.Conflict(new { error = "Email is already in use." });
            if (id.HasValue) emails.Remove(records[id.Value].Email);
            var user = new User(id ?? ++lastId, name, email);
            records[user.Id] = user;
            emails[email] = user.Id;
            return id.HasValue ? Results.Ok(user) : Results.Created($"/users/{user.Id}", user);
        }
    }

    public IResult Delete(int id)
    {
        lock (gate)
        {
            if (!records.TryGetValue(id, out var user)) return Missing();
            records.Remove(id);
            emails.Remove(user.Email);
            return Results.NoContent();
        }
    }
}
