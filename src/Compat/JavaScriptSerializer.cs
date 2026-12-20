#if NET8_0_OR_GREATER
using System;
using System.Collections.Generic;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace System.Web.Script.Serialization
{
    /// <summary>
    /// Совместимая замена System.Web.Extensions.JavaScriptSerializer для .NET 8:
    /// тот же контракт (Serialize / DeserializeObject / Deserialize&lt;T&gt; / MaxJsonLength) поверх System.Text.Json.
    /// Нужна, чтобы существующий код, JSON-кэши, правила, настройки и GSI-парсер работали без изменений.
    /// </summary>
    public class JavaScriptSerializer
    {
        private static readonly JsonSerializerOptions ReadOptions = new JsonSerializerOptions
        {
            IncludeFields = true,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private static readonly JsonSerializerOptions WriteOptions = new JsonSerializerOptions
        {
            IncludeFields = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            WriteIndented = false
        };

        private static readonly JsonDocumentOptions DocOptions = new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            MaxDepth = 256
        };

        public int MaxJsonLength { get; set; }
        public int RecursionLimit { get; set; }

        public JavaScriptSerializer()
        {
            MaxJsonLength = 2097152;
            RecursionLimit = 100;
        }

        public string Serialize(object obj)
        {
            if (obj == null) return "null";
            return JsonSerializer.Serialize(obj, obj.GetType(), WriteOptions);
        }

        public object DeserializeObject(string input)
        {
            if (string.IsNullOrEmpty(input)) throw new ArgumentException("JSON пуст", "input");
            using (JsonDocument doc = JsonDocument.Parse(input, DocOptions))
                return FromElement(doc.RootElement);
        }

        public T Deserialize<T>(string input)
        {
            if (string.IsNullOrEmpty(input)) return default(T);
            Type t = typeof(T);
            // Для object / Dictionary<string, object> возвращаем «нативный» граф (Dictionary, object[], примитивы),
            // как это делал JavaScriptSerializer: код кастует значения к Dictionary<string, object>, string, int и т.п.
            if (t == typeof(object) || t == typeof(Dictionary<string, object>))
            {
                object graph = DeserializeObject(input);
                if (graph == null) return default(T);
                return (T)graph;
            }
            return JsonSerializer.Deserialize<T>(input, ReadOptions);
        }

        public T ConvertToType<T>(object obj)
        {
            if (obj == null) return default(T);
            if (obj is T) return (T)obj;
            if (obj is string) return JsonSerializer.Deserialize<T>((string)obj, ReadOptions);
            return JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(obj, obj.GetType(), WriteOptions), ReadOptions);
        }

        private static object FromElement(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.Ordinal);
                    foreach (JsonProperty p in e.EnumerateObject()) d[p.Name] = FromElement(p.Value);
                    return d;
                case JsonValueKind.Array:
                    List<object> list = new List<object>();
                    foreach (JsonElement item in e.EnumerateArray()) list.Add(FromElement(item));
                    return list.ToArray();
                case JsonValueKind.String:
                    return e.GetString();
                case JsonValueKind.Number:
                    int i;
                    if (e.TryGetInt32(out i)) return i;
                    long l;
                    if (e.TryGetInt64(out l)) return l;
                    decimal m;
                    if (e.TryGetDecimal(out m)) return m;
                    return e.GetDouble();
                case JsonValueKind.True:
                    return true;
                case JsonValueKind.False:
                    return false;
                default:
                    return null;
            }
        }
    }
}
#endif
