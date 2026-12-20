using System;
using System.Net;

namespace DotaAssistant
{
    /// <summary>HTTP-клиент с настраиваемым таймаутом для обычных запросов к API (OpenDota, GitHub, обновления).</summary>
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

    /// <summary>HTTP-клиент с большим таймаутом для скачивания иконок/голосовых пакетов.</summary>
    public class TimeoutWebClient : WebClient
    {
        public int TimeoutMs = 30 * 60 * 1000;

        protected override WebRequest GetWebRequest(Uri address)
        {
            WebRequest r = base.GetWebRequest(address);
            if (r != null) r.Timeout = TimeoutMs;
            return r;
        }
    }

    public static class TextUtil
    {
        public static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.Length <= max) return s;
            return s.Substring(0, max) + "…";
        }
    }
}
