using System;
using System.Text;
using Arcade.Compose;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Loaded only into the test harness's extracted copy.
public sealed class UpdateWindowProbe : MonoBehaviour
{
    private bool clicked;
    public static void Begin()
    {
        var obj = new GameObject("UpdateWindowProbe");
        DontDestroyOnLoad(obj);
        obj.AddComponent<UpdateWindowProbe>();
    }

    private void Update()
    {
        string mode = Environment.GetEnvironmentVariable("AE_TEST_CHOICE");
        var action = GameObject.Find("ContinueAction");
        if (!clicked && action)
        {
            var secondary = action.GetComponent<Button>();
            var label = secondary.GetComponentInChildren<TMP_Text>().text;
            if (label.Length == 0 || !secondary.IsInteractable()) return;
            var primary = GameObject.Find("UpdateAction").GetComponent<Button>();
            string first = primary.GetComponentInChildren<TMP_Text>().text;
            Debug.Log("AE_TEST_BUTTONS " + first + "|" + label);
            if (mode == "current" || label != (mode == "offline" ? "继续使用" : "暂不更新")
                || first != (mode == "offline" ? "重试" : "立即更新"))
            { enabled = false; Application.Quit(12); return; }

            var prompt = secondary.transform.parent;
            var title = prompt.Find("Title").GetComponent<TMP_Text>();
            var scroll = prompt.Find("BodyViewport").GetComponent<ScrollRect>();
            var body = scroll.content.GetComponent<TMP_Text>();
            string reason = Environment.GetEnvironmentVariable("AE_TEST_REASON") ?? "";
            bool populated = reason.Length > 0;
            float expectedTop = populated ? -scroll.viewport.anchoredPosition.y + scroll.viewport.rect.height : title.rectTransform.rect.height;
            if (mode != "offline" && (title.text != (mode == "minor" ? "发现新版本" : "发现新版本 | 重要更新")
                || body.text != reason || body.richText || body.parseCtrlCharacters
                || scroll.gameObject.activeInHierarchy != populated
                || (scroll.viewport.rect.height > 0) != populated
                || (body.rectTransform.rect.height > 0) != populated
                || !Mathf.Approximately(-action.GetComponent<RectTransform>().anchoredPosition.y, expectedTop + 12)))
            { Debug.LogError("Unexpected update prompt geometry or text: " + title.text + " / " + body.text); enabled = false; Application.Quit(14); return; }
            if (populated)
            {
                body.ForceMeshUpdate();
                if (body.GetParsedText().TrimEnd('\0') != reason)
                { Debug.LogError("Unexpected rendered text: " + body.GetParsedText()); enabled = false; Application.Quit(15); return; }
            }
            if (mode != "offline")
                Debug.Log("AE_TEST_PROMPT " + title.text + "|" + Convert.ToBase64String(Encoding.UTF8.GetBytes(body.text))
                    + "|" + (scroll.gameObject.activeInHierarchy ? "shown" : "collapsed"));
            clicked = true;
            if (mode == "install") primary.onClick.Invoke();
            else secondary.onClick.Invoke();
        }
        if (!AdeSettingsDialog.Instance || !AdeSettingsDialog.Instance.Ready) return;
        var m = ArcadeComposeManager.Instance;
        bool cloud = m.LeftBarView.Find("Top/CloudSave").gameObject.activeSelf;
        Debug.Log("AE_TEST_EDITOR " + cloud);
        enabled = false;
        Application.Quit(mode == "install" || (mode != "current" && !clicked) ? 13 : 0);
    }
}
