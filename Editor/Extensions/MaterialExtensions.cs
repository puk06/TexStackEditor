using System;
using UnityEditor;
using UnityEngine;

namespace net.puk06.TexStackEditor.Editor.Extension
{
    internal static class MaterialExtensions
    {
        internal static bool HasTexture(this Material material, Texture texture)
        {
            bool found = false;
            ForEachTexture(material, (tex, _) =>
            {
                if (Equals(tex, texture))
                {
                    found = true;
                    return false;
                }

                return true;
            });
            return found;
        }

        internal static void ForEachTexture(this Material material, Func<Texture, string, bool> func)
        {
            if (material == null || func == null) return;

            var shader = material.shader;
            if (shader == null) return;

            int propertyCount = ShaderUtil.GetPropertyCount(shader);
            for (int i = 0; i < propertyCount; i++)
            {
                if (!shader.IsTexture(i)) continue;

                var propName = ShaderUtil.GetPropertyName(shader, i);
                if (propName == null) continue;

                var materialTexture = material.GetTexture(propName);
                if (materialTexture == null) continue;

                var resume = func(materialTexture, propName);
                if (!resume) break;
            }
        }
    }
}
