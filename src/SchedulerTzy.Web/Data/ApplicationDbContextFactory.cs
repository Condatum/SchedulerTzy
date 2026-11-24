using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace SchedulerTzy.Web.Data;

/// <summary>
/// Design-time factory enabling offline EF Core migration generation via dotnet-ef.
/// </summary>
public sealed class ApplicationDbContextFactory : IDesignTimeDbContextFactory<ApplicationDbContext>
{
    public ApplicationDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<ApplicationDbContext>();
        optionsBuilder.UseNpgsql("Host=localhost;Database=schedulertzy_design;Username=postgres");
        return new ApplicationDbContext(optionsBuilder.Options);
    }
}
