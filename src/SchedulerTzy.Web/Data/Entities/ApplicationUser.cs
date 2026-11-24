using Microsoft.AspNetCore.Identity;

namespace SchedulerTzy.Web.Data.Entities;

/// <summary>
/// Registered network creator account integrated with ASP.NET Core Identity.
/// </summary>
public class ApplicationUser : IdentityUser
{
    public string DisplayName { get; set; } = string.Empty;

    public ICollection<Channel> Channels { get; set; } = new List<Channel>();
}
