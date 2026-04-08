using Microsoft.AspNetCore.Identity;
using System.ComponentModel.DataAnnotations;

namespace TwitterClone.Models;

public sealed class User : IdentityUser
{
    [MaxLength(80)]
    public string DisplayName { get; set; } = string.Empty;

    [MaxLength(280)]
    public string? Bio { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? LastSeenAt { get; set; }

    public ICollection<Tweet> Tweets { get; set; } = new List<Tweet>();
}
