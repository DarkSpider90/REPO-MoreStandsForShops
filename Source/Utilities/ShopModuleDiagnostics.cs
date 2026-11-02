using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MoreStandsForShops.Utilities;

/// <summary>
/// Describes what the shop scene actually contains when an anchor lookup fails.
/// The stand spawners locate their anchors by scene path, so a renamed or replaced
/// vanilla module makes them silently find nothing; this turns that into a log line
/// that names the modules that are present.
/// </summary>
internal static class ShopModuleDiagnostics
{
    internal const string LevelRootPath = "Level Generator/Level";

    internal static string DescribeLevelModules()
    {
        ShopSceneCache cache = ShopSceneCache.Current;
        Transform levelRoot = cache.FindTransformByPath(LevelRootPath);

        if (levelRoot == null)
        {
            return $"\"{LevelRootPath}\" was not found. Loaded scenes: {DescribeScenes()}. " +
                   $"Active scene roots: {DescribeRoots(cache)}.";
        }

        var modules = new List<string>();
        foreach (Transform child in levelRoot)
        {
            modules.Add(child.gameObject.activeInHierarchy
                ? $"\"{child.name}\""
                : $"\"{child.name}\" (inactive)");
        }

        if (modules.Count == 0)
            return $"\"{LevelRootPath}\" has no child modules.";

        return $"{modules.Count} module(s) under \"{LevelRootPath}\": {string.Join(", ", modules)}.";
    }

    private static string DescribeScenes()
    {
        var builder = new StringBuilder();
        Scene active = SceneManager.GetActiveScene();

        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene scene = SceneManager.GetSceneAt(i);
            if (builder.Length > 0)
                builder.Append(", ");

            builder.Append($"\"{scene.name}\" (loaded={scene.isLoaded}, roots={scene.rootCount}");
            builder.Append(scene.handle == active.handle ? ", active)" : ")");
        }

        return builder.Length == 0 ? "<none>" : builder.ToString();
    }

    private static string DescribeRoots(ShopSceneCache cache)
    {
        string[] names = cache.Roots
            .Where(root => root != null)
            .Select(root => $"\"{root.name}\"")
            .ToArray();

        return names.Length == 0 ? "<none>" : string.Join(", ", names);
    }
}
