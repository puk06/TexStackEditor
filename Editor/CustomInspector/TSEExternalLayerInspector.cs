#nullable enable
using net.puk06.TexStackEditor.Editor.Services;
using net.puk06.TexStackEditor.Editor.Utils;
using UnityEditor;

namespace net.puk06.TexStackEditor.Editor
{
    [CustomEditor(typeof(TSEExternalToolLayer))]
    internal class TSEExternalLayerInspector : TSELayerNodeInspector
    {
        public override void OnInspectorGUI()
        {
            UpdateChecker.GenerateVersionLabel();
            LocalizationUtils.DrawLanguageSelectionPopup();
            EditorGUILayout.HelpBox(LocalizationUtils.Localize("Inspector.ExternalLayer.Description"), MessageType.Info);

            DrawInspectorGUI();

            bool changed = serializedObject.ApplyModifiedProperties();
            if (changed) UpdatePreview();
        }
    }
}
