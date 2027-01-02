using UnityEngine;
using Il2CppInterop.Runtime;
using UnityEngine.UI;

namespace Quartermaster.Client;

// Transparent uGUI raycast surface covering only the floating window. The
// native gear screen stays interactive everywhere else.
internal sealed class PointerShield : IDisposable
{
    private GameObject? _host;
    private RectTransform? _panel;
    public void Show(Rect r,bool fullScreen)
    {
        if(_host==null||_panel==null)
        {
            if(_host!=null)UnityEngine.Object.Destroy(_host);
            _host=new GameObject("Quartermaster.PointerShield");
            UnityEngine.Object.DontDestroyOnLoad(_host);
            var canvas=_host.AddComponent<Canvas>();
            canvas.renderMode=RenderMode.ScreenSpaceOverlay;
            canvas.overrideSorting=true;
            canvas.sortingOrder=32760;
            _host.AddComponent<GraphicRaycaster>();
            var g=new GameObject("WindowPointerArea", Il2CppType.Of<RectTransform>());
            g.transform.SetParent(_host.transform,false);
            var image=g.AddComponent<Image>();
            image.color=new Color(0,0,0,0);
            image.raycastTarget=true;
            image.canvasRenderer.cullTransparentMesh=false;
            _panel=image.rectTransform;
            _panel.anchorMin=Vector2.zero;
            _panel.anchorMax=Vector2.zero;
            _panel.pivot=Vector2.zero;
        }
        _host.SetActive(true);
        var bounds=fullScreen?new Rect(0,0,Screen.width,Screen.height):r;
        _panel!.anchoredPosition=new Vector2(bounds.x,Screen.height-bounds.yMax);
        _panel.sizeDelta=new Vector2(bounds.width,bounds.height);
    }
    public void Hide(){if(_host!=null)_host.SetActive(false);}
    public void Dispose(){if(_host!=null)UnityEngine.Object.Destroy(_host);_host=null;_panel=null;}
}
