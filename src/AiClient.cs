using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace DotaAssistant
{
    public class WebClientEx : WebClient
    {
        public int TimeoutMs = 120000;

        protected override WebRequest GetWebRequest(Uri address)
        {
            WebRequest r = base.GetWebRequest(address);
            if (r != null) r.Timeout = TimeoutMs;
            HttpWebRequest hr = r as HttpWebRequest;
            if (hr != null) hr.ReadWriteTimeout = TimeoutMs;
            return r;
        }
    }

    /// <summary>Клиент любого OpenAI-совместимого Chat Completions API (текст и изображения).</summary>
    public static class AiClient
    {
        private const string SystemPrompt =
            "Ты — опытный русскоязычный помощник по Dota 2 и специалист по исправлению технических ошибок Windows, Steam и Dota 2. " +
            "Отвечай на русском языке, структурированно, конкретно и без воды. Не выдумывай факты: если данных не хватает — так и скажи.";

        /// <summary>Локальный сервер (Ollama, LM Studio и т.п.) — работает бесплатно и без API-ключа.</summary>
        public static bool IsLocalUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            string u = url.Trim().ToLowerInvariant();
            return u.StartsWith("http://127.0.0.1") || u.StartsWith("http://localhost") || u.StartsWith("http://[::1]") || u.StartsWith("http://0.0.0.0");
        }

        /// <summary>ИИ готов к работе: есть ключ ИЛИ указан локальный бесплатный сервер.</summary>
        public static bool IsConfigured(AppSettings s)
        {
            if (s == null) return false;
            bool hasKey = !string.IsNullOrEmpty(s.AiApiKey) && s.AiApiKey.Trim().Length > 0;
            return hasKey || (IsLocalUrl(s.AiBaseUrl) && !string.IsNullOrEmpty(s.AiModel));
        }

        /// <summary>Проверка доступности ИИ-сервера без расхода токенов (запрос списка моделей).</summary>
        public static bool Ping(AppSettings s, out string info, out List<string> models)
        {
            info = "";
            models = new List<string>();
            if (s == null) { info = "Настройки ИИ не заданы"; return false; }
            string url = (s.AiBaseUrl ?? "").Trim().TrimEnd('/');
            if (url.Length == 0) { info = "Не указан адрес API (Base URL)"; return false; }
            if (url.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)) url = url.Substring(0, url.Length - "/chat/completions".Length);
            if (!IsConfigured(s)) { info = "ИИ не настроен: укажите локальный Ollama (http://127.0.0.1:11434/v1) или API-ключ"; return false; }
            bool local = IsLocalUrl(url);
            try
            {
                using (WebClientEx wc = new WebClientEx())
                {
                    wc.TimeoutMs = local ? 5000 : 15000;
                    wc.Encoding = Encoding.UTF8;
                    if (!string.IsNullOrEmpty(s.AiApiKey) && s.AiApiKey.Trim().Length > 0)
                        wc.Headers[HttpRequestHeader.Authorization] = "Bearer " + s.AiApiKey.Trim();
                    wc.Headers[HttpRequestHeader.Accept] = "application/json";
                    string resp = wc.DownloadString(url + "/models");
                    try
                    {
                        JavaScriptSerializer ser = new JavaScriptSerializer();
                        ser.MaxJsonLength = 8 * 1024 * 1024;
                        Dictionary<string, object> root = ser.DeserializeObject(resp) as Dictionary<string, object>;
                        object dataObj;
                        if (root != null && root.TryGetValue("data", out dataObj) && dataObj is object[])
                        {
                            foreach (object o in (object[])dataObj)
                            {
                                Dictionary<string, object> d = o as Dictionary<string, object>;
                                if (d != null && d.ContainsKey("id") && d["id"] != null) models.Add(d["id"].ToString());
                            }
                        }
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                if (local) info = "локальный ИИ (Ollama) не запущен: " + ex.Message;
                else info = "сервер ИИ недоступен: " + ex.Message;
                return false;
            }
            string model = string.IsNullOrEmpty(s.AiModel) ? "" : s.AiModel.Trim();
            if (models.Count == 0)
            {
                info = local
                    ? "локальный сервер (Ollama) отвечает, но модели не загружены. Выполни в терминале: ollama pull " + (model.Length > 0 ? model : "gemma3:4b")
                    : "сервер отвечает, но список моделей пуст";
                return false;
            }
            bool found = false;
            foreach (string m in models) if (string.Equals(m, model, StringComparison.OrdinalIgnoreCase)) { found = true; break; }
            if (!found)
            {
                string list = string.Join(", ", models.GetRange(0, Math.Min(8, models.Count)).ToArray());
                if (models.Count > 8) list += "…";
                info = "сервер доступен, но модели «" + model + "» нет. Доступные: " + list;
                return false;
            }
            info = (local ? "локальный ИИ (Ollama)" : "API") + " готов · модель " + model;
            return true;
        }

        private static readonly object _chatLock = new object();
        private static int _chatActive = 0;
        private static long _lastFinishedUtcTicks = 0;
        private static long _lastDurationMs = 0;

        /// <summary>Идёт ли сейчас запрос к ИИ (локальному или облачному) — авто-задачи не должны запускать второй одновременно.</summary>
        public static bool IsBusy { get { return Thread.VolatileRead(ref _chatActive) > 0; } }

        /// <summary>
        /// Пауза перед следующим автоматическим запросом к ИИ: не меньше 8 сек и не меньше длительности
        /// предыдущего ответа (до 45 сек). Так локальная модель/видеокарта и процессор успевают остыть,
        /// а авто-задачи не запускаются впритык одна за другой. Ручные запросы эту паузу игнорируют.
        /// </summary>
        public static bool AutoGapElapsed()
        {
            long fin = Interlocked.Read(ref _lastFinishedUtcTicks);
            if (fin == 0) return true;
            double elapsed;
            try { elapsed = (DateTime.UtcNow - new DateTime(fin, DateTimeKind.Utc)).TotalSeconds; }
            catch { return true; }
            long dur = Interlocked.Read(ref _lastDurationMs);
            double gap = Math.Max(8.0, Math.Min(45.0, dur / 1000.0));
            return elapsed >= gap;
        }

        /// <summary>
        /// Запрос к ИИ. Все запросы выполняются строго по одному (локальная Ollama/видеокарта не захлёбывается
        /// от параллельных запросов «экранный ИИ + ИИ оверлея + авто-сканирование кастов»).
        /// Если предыдущий запрос всё ещё выполняется дольше 8 секунд, новый не ставится в бесконечную очередь.
        /// </summary>
        public static string Chat(AppSettings s, string prompt, byte[] jpeg)
        {
            Interlocked.Increment(ref _chatActive);
            try
            {
                bool entered = Monitor.TryEnter(_chatLock, 8000);
                if (!entered)
                    throw new Exception("ИИ ещё отвечает на предыдущий запрос — подождите несколько секунд и попробуйте снова.");
                DateTime started = DateTime.UtcNow;
                try
                {
                    return ChatCore(s, prompt, jpeg);
                }
                finally
                {
                    try
                    {
                        double dur = (DateTime.UtcNow - started).TotalSeconds;
                        Interlocked.Exchange(ref _lastDurationMs, (long)Math.Max(0, Math.Round(dur * 1000.0)));
                        Interlocked.Exchange(ref _lastFinishedUtcTicks, DateTime.UtcNow.Ticks);
                    }
                    catch { }
                    Monitor.Exit(_chatLock);
                }
            }
            finally
            {
                Interlocked.Decrement(ref _chatActive);
            }
        }

        private static string ChatCore(AppSettings s, string prompt, byte[] jpeg)
        {
            if (s == null || !IsConfigured(s))
                throw new Exception("ИИ не настроен. Откройте «Настройки» → «ИИ-анализ»: укажите локальный бесплатный сервер (например Ollama: http://127.0.0.1:11434/v1) или API-ключ бесплатного/платного тарифа.");
            if (string.IsNullOrEmpty(s.AiBaseUrl))
                throw new Exception("Не задан адрес API (Base URL).");

            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls | SecurityProtocolType.Tls11; } catch { }
            try { ServicePointManager.Expect100Continue = false; } catch { }

            string url = s.AiBaseUrl.Trim().TrimEnd('/');
            if (!url.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)) url += "/chat/completions";

            List<object> messages = new List<object>();
            Dictionary<string, object> sys = new Dictionary<string, object>();
            sys["role"] = "system";
            sys["content"] = SystemPrompt;
            messages.Add(sys);

            Dictionary<string, object> user = new Dictionary<string, object>();
            user["role"] = "user";
            if (jpeg != null && jpeg.Length > 0)
            {
                List<object> content = new List<object>();
                Dictionary<string, object> textPart = new Dictionary<string, object>();
                textPart["type"] = "text";
                textPart["text"] = prompt;
                content.Add(textPart);
                Dictionary<string, object> imgPart = new Dictionary<string, object>();
                imgPart["type"] = "image_url";
                Dictionary<string, object> imgUrl = new Dictionary<string, object>();
                imgUrl["url"] = "data:image/jpeg;base64," + Convert.ToBase64String(jpeg);
                imgPart["image_url"] = imgUrl;
                content.Add(imgPart);
                user["content"] = content;
            }
            else
            {
                user["content"] = prompt;
            }
            messages.Add(user);

            Dictionary<string, object> body = new Dictionary<string, object>();
            body["model"] = string.IsNullOrEmpty(s.AiModel) ? "gpt-4o-mini" : s.AiModel.Trim();
            body["messages"] = messages;
            body["temperature"] = 0.3;
            body["max_tokens"] = 1400;
            if (jpeg != null) body["max_tokens"] = 1200;

            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 64 * 1024 * 1024;
            string json = ser.Serialize(body);

            using (WebClientEx wc = new WebClientEx())
            {
                wc.TimeoutMs = IsLocalUrl(url) ? 150000 : 120000;
                wc.Encoding = Encoding.UTF8;
                if (!string.IsNullOrEmpty(s.AiApiKey) && s.AiApiKey.Trim().Length > 0)
                    wc.Headers[HttpRequestHeader.Authorization] = "Bearer " + s.AiApiKey.Trim();
                wc.Headers[HttpRequestHeader.ContentType] = "application/json";
                wc.Headers[HttpRequestHeader.Accept] = "application/json";
                string resp;
                try
                {
                    resp = wc.UploadString(url, "POST", json);
                }
                catch (WebException wex)
                {
                    string detail = "";
                    try
                    {
                        if (wex.Response != null)
                        {
                            using (StreamReader sr = new StreamReader(wex.Response.GetResponseStream(), Encoding.UTF8))
                                detail = sr.ReadToEnd();
                        }
                    }
                    catch { }
                    string msg = "Ошибка запроса к ИИ: " + wex.Message;
                    if (detail.Length > 0) msg += "\n" + Truncate(detail, 600);
                    throw new Exception(msg);
                }

                JavaScriptSerializer dser = new JavaScriptSerializer();
                dser.MaxJsonLength = 16 * 1024 * 1024;
                Dictionary<string, object> root = dser.DeserializeObject(resp) as Dictionary<string, object>;
                if (root == null) throw new Exception("Пустой ответ API. Ответ: " + Truncate(resp, 400));
                object errObj;
                if (root.TryGetValue("error", out errObj) && errObj != null)
                    throw new Exception("API вернул ошибку: " + Truncate(dser.Serialize(errObj), 600));

                object choicesObj;
                if (!root.TryGetValue("choices", out choicesObj) || !(choicesObj is object[]))
                    throw new Exception("Неожиданный формат ответа API: " + Truncate(resp, 400));
                object[] choices = (object[])choicesObj;
                if (choices.Length == 0) throw new Exception("API вернул пустой список вариантов ответа.");
                Dictionary<string, object> ch = choices[0] as Dictionary<string, object>;
                if (ch == null) throw new Exception("Неожиданный формат ответа API: " + Truncate(resp, 400));
                object msgObj;
                if (!ch.TryGetValue("message", out msgObj) || !(msgObj is Dictionary<string, object>))
                    throw new Exception("Неожиданный формат ответа API: " + Truncate(resp, 400));
                Dictionary<string, object> msgDict = (Dictionary<string, object>)msgObj;
                object contentObj;
                if (!msgDict.TryGetValue("content", out contentObj) || contentObj == null)
                    throw new Exception("Модель вернула пустой ответ (возможно, превышен лимит или запрос отклонён).");
                string content = "";
                if (contentObj is string) content = (string)contentObj;
                else if (contentObj is object[])
                {
                    foreach (object part in (object[])contentObj)
                    {
                        Dictionary<string, object> pd = part as Dictionary<string, object>;
                        if (pd != null && pd.ContainsKey("text") && pd["text"] is string) content += (string)pd["text"];
                    }
                }
                content = (content ?? "").Trim();
                if (content.Length == 0) throw new Exception("Модель вернула пустой текст ответа.");
                return content;
            }
        }

        public static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.Length <= max) return s;
            return s.Substring(0, max) + "…";
        }
    }
}
