using UnityEngine;

namespace net.puk06.TexStackEditor.Utils
{
    public static class DummyRenderTexture
    {
        private static RenderTexture _instance;
        public static RenderTexture Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = new RenderTexture(1, 1, 0) { enableRandomWrite = true };
                    _instance.Create();
                }
                
                return _instance;
            }
        }
    }
}
