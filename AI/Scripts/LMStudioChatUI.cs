using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

// <summary>
// 簡單的 LM Studio 對談 UI：
// 使用 OpenAI 相容 /chat/completions 端點
// 維持 messages 對話歷史
// 可自訂系統提示詞與 API 參數
// </summary>
public class LMStudioChatUI : MonoBehaviour
{
    [Header("=== UI References ===")]
    public Text ChatLogText;                         // 顯示對話
    public InputField UserInputField;             // 輸入欄位
    public Button SendButton;                      // 送出按鈕
    public InputField SystemPromptInput;    // (可選) 系統提示詞輸入

    [Header("=== Server Config ===")]
    public string BaseUrl = "http://127.0.0.1:1234/v1";
    public string Model = "openai/gpt-oss-20b";
    public string ApiKey = "lm-studio";      // LM Studio 通常可用任意字串

    [Header("=== Generation Params ===")]
    [Range(0f, 2f)] public float temperature = 0.7f;
    [Range(1, 8192)] public int max_tokens = 512;
    public float requestTimeout = 120f;      // 秒

    // 對話歷史
    private readonly List<Message> _messages = new List<Message>();

    // 預設系統提示詞（若 SystemPromptInput 沒填就用這個）
    private const string DefaultSystemPrompt = "你是 AI 助理，請以簡潔、有條理的方式回答。";

    // UI 捲動：讓最新訊息可見
    private ScrollRect _scrollRect;

    private void Awake()
    {
        if (SendButton != null)
            SendButton.onClick.AddListener(OnClickSend);

        _scrollRect = ChatLogText ? ChatLogText.GetComponentInParent<ScrollRect>() : null;

        InitConversation();
        RedrawChatLog();
    }

    private void InitConversation()
    {
        _messages.Clear();

        string sys = DefaultSystemPrompt;
        if (SystemPromptInput != null && !string.IsNullOrWhiteSpace(SystemPromptInput.text))
            sys = SystemPromptInput.text.Trim();

        _messages.Add(new Message { role = "system", content = sys });
    }

    private void OnClickSend()
    {
        var userText = UserInputField != null ? UserInputField.text : "";
        if (string.IsNullOrWhiteSpace(userText))
            return;

        // 加入使用者訊息
        _messages.Add(new Message { role = "user", content = userText.Trim() });
        AppendToChatLog($"[User]\n{userText.Trim()}\n");

        // 清空輸入框
        if (UserInputField) UserInputField.text = "";

        // 發送請求
        StartCoroutine(SendChatCompletionRequest());
    }

    private System.Collections.IEnumerator SendChatCompletionRequest()
    {
        // 組合請求 body
        var reqBody = new ChatCompletionRequest
        {
            model = Model,
            temperature = temperature,
            max_tokens = max_tokens,
            messages = _messages.ToArray()
        };

        string url = $"{BaseUrl.TrimEnd('/')}/chat/completions";
        string json = JsonUtility.ToJson(reqBody);

        using (var req = new UnityWebRequest(url, "POST"))
        {
            byte[] payload = Encoding.UTF8.GetBytes(json);
            req.uploadHandler = new UploadHandlerRaw(payload);
            req.downloadHandler = new DownloadHandlerBuffer();

            req.SetRequestHeader("Content-Type", "application/json");
            // OpenAI 相容 API 慣例仍加上 Authorization；LM Studio 端通常不嚴格檢查
            if (!string.IsNullOrEmpty(ApiKey))
                req.SetRequestHeader("Authorization", $"Bearer {ApiKey}");

            req.timeout = Mathf.CeilToInt(requestTimeout);

            // 送出
            yield return req.SendWebRequest();

#if UNITY_2020_2_OR_NEWER
            bool hasError = req.result != UnityWebRequest.Result.Success;
#else
            bool hasError = req.isNetworkError || req.isHttpError;
#endif

            if (hasError)
            {
                AppendToChatLog($"[Error]\nHTTP {req.responseCode}: {req.error}\nBody: {req.downloadHandler.text}\n");
                yield break;
            }

            // 解析回應
            var jsonText = req.downloadHandler.text;

            ChatCompletionResponse resp = null;
            try
            {
                resp = JsonUtility.FromJson<ChatCompletionResponse>(jsonText);
            }
            catch (Exception e)
            {
                AppendToChatLog($"[Error]\nJSON parse failed: {e.Message}\nRaw: {jsonText}\n");
                yield break;
            }

            if (resp == null || resp.choices == null || resp.choices.Length == 0 || resp.choices[0].message == null)
            {
                AppendToChatLog($"[Error]\nUnexpected response.\nRaw: {jsonText}\n");
                yield break;
            }

            string assistantText = resp.choices[0].message.content ?? "";
            _messages.Add(new Message { role = "assistant", content = assistantText });

            AppendToChatLog($"[Assistant]\n{assistantText}\n");
        }
    }

    private void AppendToChatLog(string text)
    {
        if (!ChatLogText) return;

        // 簡單追加
        ChatLogText.text += (ChatLogText.text.Length > 0 ? "\n" : "") + text.TrimEnd();

        // 捲到最底
        if (_scrollRect)
        {
            Canvas.ForceUpdateCanvases();
            _scrollRect.verticalNormalizedPosition = 0f;
            Canvas.ForceUpdateCanvases();
        }
    }

    private void RedrawChatLog()
    {
        if (!ChatLogText) return;

        var sb = new StringBuilder();
        foreach (var m in _messages)
        {
            if (m.role == "system") continue; // 系統提示詞不顯示在聊天區（可改為顯示）
            string tag = m.role == "user" ? "[User]" : "[Assistant]";
            sb.AppendLine($"{tag}\n{m.content}\n");
        }
        ChatLogText.text = sb.ToString();

        if (_scrollRect)
        {
            Canvas.ForceUpdateCanvases();
            _scrollRect.verticalNormalizedPosition = 0f;
            Canvas.ForceUpdateCanvases();
        }
    }

    #region OpenAI-compatible DTOs

    [Serializable]
    public class Message
    {
        public string role;     // "system" | "user" | "assistant"
        public string content;
    }

    [Serializable]
    public class ChatCompletionRequest
    {
        public string model;
        public Message[] messages;
        public float temperature = 0.7f;
        public int max_tokens = 512;
        // 需要可再加 top_p, presence_penalty, frequency_penalty 等
        // public bool stream = false; // 本範例採非串流
    }

    [Serializable]
    public class ChatCompletionResponse
    {
        public string id;
        public string @object;
        public long created;
        public string model;
        public Choice[] choices;
        public Usage usage;  // 可能為 null
    }

    [Serializable]
    public class Choice
    {
        public int index;
        public Message message;
        public string finish_reason;
    }

    [Serializable]
    public class Usage
    {
        public int prompt_tokens;
        public int completion_tokens;
        public int total_tokens;
    }

    #endregion
}
