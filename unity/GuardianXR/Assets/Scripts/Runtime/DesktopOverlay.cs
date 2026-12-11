using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace Guardian.XR
{
    /// <summary>Screen-space desktop hints and the F2 bridge card. Hidden while a headset is active.</summary>
    public sealed class DesktopOverlay : MonoBehaviour
    {
        public GameObject root;
        public TMP_Text inputText;
        public GameObject commandingPill;
        public GameObject bridgeCard;
        public TMP_InputField urlField;
        public Button reconnectButton;

        public bool UrlFocused
        {
            get { return urlField != null && urlField.isFocused; }
        }

        public string Url
        {
            get { return urlField != null && urlField.text != null ? urlField.text : ""; }
        }

        public void SetUrl(string url)
        {
            if (urlField != null) urlField.SetTextWithoutNotify(url ?? "");
        }

        public void SetDesktop(bool desktop)
        {
            if (root != null && root.activeSelf != desktop) root.SetActive(desktop);
        }

        public void ToggleBridge()
        {
            if (bridgeCard == null) return;
            bridgeCard.SetActive(!bridgeCard.activeSelf);
        }

        public void SetStatus(double normalized, bool commanding)
        {
            if (inputText != null)
            {
                float clamped = (float)normalized;
                if (float.IsNaN(clamped) || float.IsInfinity(clamped)) clamped = 0f;
                if (clamped < 0f) clamped = 0f;
                if (clamped > 1f) clamped = 1f;
                int pct = Mathf.RoundToInt(clamped * 100f);
                inputText.text = "Input " + pct.ToString(CultureInfo.InvariantCulture) + " %";
            }
            if (commandingPill != null && commandingPill.activeSelf != commanding)
                commandingPill.SetActive(commanding);
        }
    }
}
