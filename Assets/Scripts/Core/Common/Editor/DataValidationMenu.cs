using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Core.Common.Editor
{
    /// <summary>프로젝트의 검증할 수 있는 에셋(<see cref="IDataValidatable"/>을 구현한 ScriptableObject)을 모두 검사해 문제를 콘솔에 남긴다. 로그를 누르면 Project 창에서 그 에셋이 강조된다. 알리기만 하고 아무것도 막지 않는다.</summary>
    /// <remarks>UE: Tools ▸ Validate Data</remarks>
    public static class DataValidationMenu
    {
        public const string LogPrefix = "[DataValidation]";

        private static readonly string[] SearchFolders = { "Assets" };

        [MenuItem("Tools/Ability System/Validate Data Assets")]
        public static void ValidateAllAssets()
        {
            List<ScriptableObject> assets = FindValidatableAssets();
            int invalidAssetCount = 0;
            int errorCount = 0;
            int warningCount = 0;
            foreach (ScriptableObject asset in assets)
            {
                var context = new DataValidationContext();
                ((IDataValidatable)asset).IsDataValid(context, asset.name);
                if (context.Issues.Count == 0)
                {
                    continue;
                }

                invalidAssetCount++;
                foreach (DataValidationIssue issue in context.Issues)
                {
                    if (issue.Severity == DataValidationSeverity.Error)
                    {
                        errorCount++;
                        Debug.LogError($"{LogPrefix} {issue.Message}", asset);
                    }
                    else
                    {
                        warningCount++;
                        Debug.LogWarning($"{LogPrefix} {issue.Message}", asset);
                    }
                }
            }

            Debug.Log($"{LogPrefix} 에셋 {assets.Count}개 검사 — 문제 있는 에셋 {invalidAssetCount}개, 오류 {errorCount}개, 경고 {warningCount}개.");
        }

        /// <summary>Assets 폴더에서 <see cref="IDataValidatable"/>을 구현한 ScriptableObject 에셋을 경로 순으로 모은다. 새 데이터 타입도 인터페이스만 구현하면 들어온다.</summary>
        public static List<ScriptableObject> FindValidatableAssets()
        {
            var paths = new SortedSet<string>(StringComparer.Ordinal);
            foreach (Type type in TypeCache.GetTypesDerivedFrom<IDataValidatable>())
            {
                if (type.IsAbstract || !typeof(ScriptableObject).IsAssignableFrom(type))
                {
                    continue;
                }

                foreach (string guid in AssetDatabase.FindAssets($"t:{type.Name}", SearchFolders))
                {
                    paths.Add(AssetDatabase.GUIDToAssetPath(guid));
                }
            }

            var assets = new List<ScriptableObject>();
            foreach (string path in paths)
            {
                // 짧은 이름이 같은 다른 타입이 함께 걸릴 수 있어 실제로 구현했는지 다시 본다
                Object asset = AssetDatabase.LoadMainAssetAtPath(path);
                if (asset is ScriptableObject scriptableObject and IDataValidatable)
                {
                    assets.Add(scriptableObject);
                }
            }

            return assets;
        }
    }
}
