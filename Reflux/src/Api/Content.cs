using System.Text.RegularExpressions;

namespace Reflux.Api;

public enum AssetKind { Texture, StaticMesh, SkeletalMesh, Sound, Material, TextureParameter }

public static class GameAssets
{
    /// <summary>Convert a cooked package path to an Unreal object path. Supports /Game and /Engine.</summary>
    public static string ObjectPath(string path)
    {
        if (path.Length > 512 || !Regex.IsMatch(path, @"\A/(Game|Engine)/([\p{L}\p{N}_-]+/)*[\p{L}\p{N}_-]+(\.[\p{L}\p{N}_-]+)?\z"))
            throw new ArgumentException("Use a mounted Unreal path such as /Game/Models/Chair or /Game/Models/Chair.Chair.");
        return path.Contains('.') ? path : path + "." + path[(path.LastIndexOf('/') + 1)..];
    }

    /// <summary>Apply an asset to a component, UMG Image or dynamic material on the game thread.
    /// Returns the previous asset path if available. Writes last until changed or the target is destroyed.</summary>
    public static Task<string> SetAssetAsync(this IGameObject root, string path, AssetKind kind,
        string asset, int slot = 0, string parameter = "")
    {
        if (!Enum.IsDefined(kind) || slot < 0 || slot > 255 || (kind != AssetKind.Material && slot != 0))
            throw new ArgumentException("Expected a known asset kind and a valid material slot.");
        if (kind == AssetKind.TextureParameter ? !Regex.IsMatch(parameter, @"\A[\p{L}\p{N}_ .-]{1,128}\z") : parameter != "")
            throw new ArgumentException("Specify a parameter name only for TextureParameter.");
        return root.RequestAsync("asset", path, $"{kind}|{ObjectPath(asset)}|{slot}|{parameter}");
    }

    public static Task<string> SetAssetAsync(this UnrealView target, AssetKind kind, string asset,
        int slot = 0, string parameter = "") =>
        target.UnrealTarget.SetAssetAsync(target.UnrealPath, kind, asset, slot, parameter);

    /// <summary>At the title screen, swap two mounted assets on a detached test object and verify both assignments.</summary>
    public static Task<string> TestAssetSwapAsync(this IGame game, AssetKind kind, string first, string second)
    {
        if (!game.IsTitleOpen || kind is not (AssetKind.StaticMesh or AssetKind.Texture or AssetKind.Sound))
            throw new InvalidOperationException("Test static meshes, textures and sounds on the title screen.");
        if (ObjectPath(first) == ObjectPath(second)) throw new ArgumentException("Choose two different assets.");
        return game.Title.RequestAsync("preview", "", $"{kind}|{ObjectPath(first)}|{ObjectPath(second)}");
    }
}
