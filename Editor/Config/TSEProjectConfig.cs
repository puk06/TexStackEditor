#nullable enable
using net.puk06.TexStackEditor.Editor.Services.Graphics;
using UnityEditor;
using UnityEngine;

namespace net.puk06.TexStackEditor.Editor.Config
{
    [FilePath("ProjectSettings/TexStackEditor/TSEProjectConfig.asset", FilePathAttribute.Location.ProjectFolder)]
    internal sealed class TSEProjectConfig : ScriptableSingleton<TSEProjectConfig>
    {
        [SerializeField] private TSEGraphicsBackendKind graphicsBackend = TSEGraphicsBackendKind.BuiltIn;

        internal TSEGraphicsBackendKind GraphicsBackend
        {
            get => graphicsBackend;
            set
            {
                if (graphicsBackend == value) return;
                graphicsBackend = value;
                Save(true);
            }
        }
    }
}
