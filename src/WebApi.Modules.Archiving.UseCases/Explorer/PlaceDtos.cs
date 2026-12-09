using System.Text.Json;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Explorer;

/// <summary>
/// The shapes of the Files explorer's place contract (Storage's "Places from other modules"): this module answers
/// <c>/api/archiving/explorer/{place,list,children,command}</c> and Storage's explorer shows the "Central archive" place.
/// JSON in the web's camelCase; ids are this module's own (<c>archive</c>, <c>c:{guid}</c>, <c>a:{guid}</c>).
/// </summary>
public sealed record PlaceInfoDto(string Id, string Name, string Icon, bool HasChildren, IReadOnlyList<PlaceMenuItemDto> MenuItems);

public sealed record PlaceMenuItemDto(string Id, string Label, string Icon, bool Single);

public sealed record PlaceRowDto(string Label, string Value);

public sealed record PlaceEntryDto(string Id, string Name, string Kind, long? Size, string? ContentType, DateTimeOffset? Modified, DateTimeOffset? Created,
    bool? HasChildren, string? Thumbnail, string? Icon, string? Type, string? Tooltip, IReadOnlyList<PlaceRowDto> Properties, IReadOnlyList<string> Commands);

public sealed record PlaceFolderDto(string Id, string Name);

public sealed record PlaceListingDto(PlaceFolderDto Folder, IReadOnlyList<PlaceFolderDto> Path, IReadOnlyList<PlaceEntryDto> Items, IReadOnlyList<string> Commands);

public sealed record PlaceNodeDto(string Id, string Name, bool HasChildren);

public sealed record PlaceItemRefDto(string Id, string? Name, string? Kind);

public sealed record PlaceCommandRequestDto(string Command, string? FolderId, IReadOnlyList<PlaceItemRefDto>? Items, JsonElement? Args);

public sealed record PlaceToastDto(string Text, string Kind);

/// <summary>The user is asked first (a dialog of a module); the explorer sends the same command again with the answer as <c>args</c>.</summary>
public sealed record PlaceAskDto(string Dialog, object? Parameters, string? Title);

/// <summary><see cref="Open"/> is the first link; <see cref="Opens"/> every link when several files were chosen (a Storage that does not know it opens the first).</summary>
public sealed record PlaceCommandResultDto(bool? Refresh = null, string? Open = null, PlaceToastDto? Toast = null, PlaceAskDto? Ask = null, IReadOnlyList<string>? Opens = null);
