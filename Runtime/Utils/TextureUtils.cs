using UnityEngine;

namespace net.puk06.TexStackEditor.Utils
{
    public static class TextureUtils
    {
        public static void ApplyStreamingMipmaps(this Texture2D texture)
        {
#if UNITY_EDITOR
            var textureObject = new UnityEditor.SerializedObject(texture);
            var streamingMipmapsProperty = textureObject.FindProperty("m_StreamingMipmaps");
            if (streamingMipmapsProperty != null) streamingMipmapsProperty.boolValue = true;
            textureObject.ApplyModifiedPropertiesWithoutUndo();
#endif
        }
    }
}
