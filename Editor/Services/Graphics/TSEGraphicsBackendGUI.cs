#nullable enable
using System.Linq;
using net.puk06.TexStackEditor.Editor.Config;
using net.puk06.TexStackEditor.Editor.Utils;
using UnityEditor;
using UnityEngine;

namespace net.puk06.TexStackEditor.Editor.Services.Graphics
{
    internal static class TSEGraphicsBackendGUI
    {
        internal static string GetDisplayName(TSEGraphicsBackendKind kind)
        {
            return kind switch
            {
                TSEGraphicsBackendKind.BuiltIn => LocalizationUtils.Localize("EditorWindow.Backend.Option.BuiltIn"),
                TSEGraphicsBackendKind.TexTransCoreUnity => LocalizationUtils.Localize("EditorWindow.Backend.Option.TexTransCoreUnity"),
                TSEGraphicsBackendKind.TexTransCoreWgpu => LocalizationUtils.Localize("EditorWindow.Backend.Option.TexTransCoreWgpu"),
                _ => kind.ToString(),
            };
        }

        internal static void DrawBackendSelector()
        {
            var config = TSEProjectConfig.instance;
            var available = TSEGraphicsBackendSelector.GetAvailableBackends();
            var labels = available.Select(GetDisplayName).ToArray();
            var current = config.GraphicsBackend;
            var currentIndex = available.IndexOf(current);

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUI.indentLevel = 1;

            EditorGUILayout.LabelField(LocalizationUtils.Localize("EditorWindow.Backend.Section"), EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(LocalizationUtils.Localize("EditorWindow.Backend.Description"), MessageType.Info);

            if (currentIndex < 0)
            {
                EditorGUILayout.HelpBox(
                    string.Format(
                        LocalizationUtils.Localize("EditorWindow.Backend.Unavailable"),
                        GetDisplayName(current),
                        TSEGraphicsBackendSelector.GetRequiredPackageName(current)
                    ),
                    MessageType.Warning
                );

                if (GUILayout.Button(LocalizationUtils.Localize("EditorWindow.Backend.Button.UseBuiltIn")))
                {
                    config.GraphicsBackend = TSEGraphicsBackendKind.BuiltIn;
                    current = config.GraphicsBackend;
                    currentIndex = available.IndexOf(current);
                }
            }

            var popupIndex = currentIndex >= 0 ? currentIndex : 0;
            var newIndex = EditorGUILayout.Popup(
                LocalizationUtils.Localize("EditorWindow.Backend.Label"),
                popupIndex,
                labels
            );

            if (newIndex != popupIndex)
            {
                config.GraphicsBackend = available[newIndex];
                current = config.GraphicsBackend;
            }

            if (current == TSEGraphicsBackendKind.TexTransCoreWgpu && TSEGraphicsBackendSelector.IsWgpuBuildAvailable)
            {
                EditorGUILayout.HelpBox(LocalizationUtils.Localize("EditorWindow.Backend.WgpuExperimental"), MessageType.Warning);
            }

            EditorGUI.indentLevel = 0;
            EditorGUILayout.EndVertical();
        }
    }
}
