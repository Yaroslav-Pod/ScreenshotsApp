namespace Screenshots.App.ViewModels;

/// <summary>One entry of the gallery's album menu. <c>Id</c> is null for "All albums"; two options are the same album when their ids match.</summary>
/// <param name="Path">The folder path, shown as the entry's tooltip; null for "All albums".</param>
public sealed record AlbumOption(long? Id, string Name, string? Path);
