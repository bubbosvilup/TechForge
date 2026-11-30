namespace TechForge.Infrastructure;

/// <summary>Local storage configuration; paths are never silently redirected.</summary>
public sealed class LocalDataOptions
{
    public string DirectoryPath { get; set; } = Path.Combine(AppContext.BaseDirectory, "Data");
}
