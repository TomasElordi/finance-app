using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace api.Data;

// Used by the dotnet-ef tools (migrations add, database update, migrations bundle) instead
// of running Program.cs, which needs the JWT settings and the app's database user.
// The real connection string comes from --connection; this one only builds the model.
public class AppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(Environment.GetEnvironmentVariable("MIGRATIONS_CONNECTION") ?? "Host=localhost")
            .UseSnakeCaseNamingConvention()
            .Options);
}
