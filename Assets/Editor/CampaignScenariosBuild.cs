using System.IO;
using UnityEngine;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

/// <summary>
/// The campaign missions' scenarios are read as plain files (FrontEndSettings.campaignFolders, under the game's data
/// folder). In a build, Resources is packed into the game's assets and its .dat files are not on disk, so the
/// campaign reported "mission 1.1 doesn't exist". The scenarios are copied into StreamingAssets, which ships as files,
/// just before a build, and removed again after it, so the repo never holds the copy.
/// </summary>
public class CampaignScenariosBuild : IPreprocessBuildWithReport, IPostprocessBuildWithReport {
    const string Source = "Assets/Resources/Campaign/Scenarios";
    const string Target = "Assets/StreamingAssets/Campaign/Scenarios";

    public int callbackOrder { get { return 0; } }

    public void OnPreprocessBuild(BuildReport report) {
        Remove();
        Directory.CreateDirectory(Target);
        foreach (string file in Directory.GetFiles(Source, "*.dat")) {
            File.Copy(file, Path.Combine(Target, Path.GetFileName(file)), true);
        }
        AssetDatabase.Refresh();
    }

    public void OnPostprocessBuild(BuildReport report) { Remove(); }

    static void Remove() {
        if (AssetDatabase.IsValidFolder(Target)) AssetDatabase.DeleteAsset(Target);
        // The folders made for it, if nothing else is in them.
        foreach (string folder in new[] { "Assets/StreamingAssets/Campaign", "Assets/StreamingAssets" }) {
            if (AssetDatabase.IsValidFolder(folder) && Directory.GetFileSystemEntries(folder.Replace("Assets", Application.dataPath)).Length == 0) {
                AssetDatabase.DeleteAsset(folder);
            }
        }
        AssetDatabase.Refresh();
    }
}
