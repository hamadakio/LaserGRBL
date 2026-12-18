using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;

namespace LaserGRBL.AI
{
    public static class AiJsonHelper
    {
        private const int MaxJsonLen = 20 * 1024 * 1024;

        private static JavaScriptSerializer CreateSerializer()
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = MaxJsonLen;
            serializer.RecursionLimit = 100;
            return serializer;
        }

        public static string Serialize(object value)
        {
            return CreateSerializer().Serialize(value);
        }

        public static Dictionary<string, object> DeserializeDict(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

            object parsed = CreateSerializer().DeserializeObject(json);
            Dictionary<string, object> dict = parsed as Dictionary<string, object>;
            if (dict == null)
                return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

            return new Dictionary<string, object>(dict, StringComparer.OrdinalIgnoreCase);
        }

        public static object DeserializeObject(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;

            return CreateSerializer().DeserializeObject(json);
        }

        public static string GetString(IDictionary<string, object> dict, string key, string defaultValue = null)
        {
            if (dict == null || string.IsNullOrEmpty(key))
                return defaultValue;

            object value;
            if (!TryGetCaseInsensitive(dict, key, out value) || value == null)
                return defaultValue;

            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        public static int GetInt(IDictionary<string, object> dict, string key, int defaultValue = 0)
        {
            double? parsed = TryGetDouble(dict, key);
            if (!parsed.HasValue)
                return defaultValue;

            return (int)Math.Round(parsed.Value);
        }

        public static int? GetNullableInt(IDictionary<string, object> dict, string key)
        {
            double? parsed = TryGetDouble(dict, key);
            if (!parsed.HasValue)
                return null;

            return (int)Math.Round(parsed.Value);
        }

        public static double GetDouble(IDictionary<string, object> dict, string key, double defaultValue = 0.0)
        {
            double? parsed = TryGetDouble(dict, key);
            return parsed.HasValue ? parsed.Value : defaultValue;
        }

        public static double? GetNullableDouble(IDictionary<string, object> dict, string key)
        {
            return TryGetDouble(dict, key);
        }

        public static bool GetBool(IDictionary<string, object> dict, string key, bool defaultValue = false)
        {
            if (dict == null || string.IsNullOrEmpty(key))
                return defaultValue;

            object value;
            if (!TryGetCaseInsensitive(dict, key, out value) || value == null)
                return defaultValue;

            if (value is bool)
                return (bool)value;

            bool parsed;
            if (bool.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), out parsed))
                return parsed;

            return defaultValue;
        }

        public static bool? GetNullableBool(IDictionary<string, object> dict, string key)
        {
            if (dict == null || string.IsNullOrEmpty(key))
                return null;

            object value;
            if (!TryGetCaseInsensitive(dict, key, out value) || value == null)
                return null;

            if (value is bool)
                return (bool)value;

            bool parsed;
            if (bool.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), out parsed))
                return parsed;

            return null;
        }

        public static Dictionary<string, object> GetDict(IDictionary<string, object> dict, string key)
        {
            if (dict == null || string.IsNullOrEmpty(key))
                return null;

            object value;
            if (!TryGetCaseInsensitive(dict, key, out value) || value == null)
                return null;

            Dictionary<string, object> inner = value as Dictionary<string, object>;
            return inner;
        }

        public static List<object> GetList(IDictionary<string, object> dict, string key)
        {
            if (dict == null || string.IsNullOrEmpty(key))
                return null;

            object value;
            if (!TryGetCaseInsensitive(dict, key, out value) || value == null)
                return null;

            object[] arr = value as object[];
            if (arr != null)
                return new List<object>(arr);

            ArrayList arrayList = value as ArrayList;
            if (arrayList != null)
            {
                List<object> list = new List<object>(arrayList.Count);
                foreach (object item in arrayList)
                    list.Add(item);
                return list;
            }

            List<object> typed = value as List<object>;
            if (typed != null)
                return typed;

            IEnumerable enumerable = value as IEnumerable;
            if (enumerable != null && !(value is string))
            {
                List<object> list = new List<object>();
                foreach (object item in enumerable)
                    list.Add(item);
                return list;
            }

            return null;
        }

        private static double? TryGetDouble(IDictionary<string, object> dict, string key)
        {
            if (dict == null || string.IsNullOrEmpty(key))
                return null;

            object value;
            if (!TryGetCaseInsensitive(dict, key, out value) || value == null)
                return null;

            if (value is int) return (int)value;
            if (value is long) return (long)value;
            if (value is float) return (float)value;
            if (value is double) return (double)value;
            if (value is decimal) return (double)(decimal)value;

            double parsed;
            string s = Convert.ToString(value, CultureInfo.InvariantCulture);
            if (double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out parsed))
                return parsed;

            return null;
        }

        private static bool TryGetCaseInsensitive(IDictionary<string, object> dict, string key, out object value)
        {
            if (dict.TryGetValue(key, out value))
                return true;

            foreach (KeyValuePair<string, object> kvp in dict)
            {
                if (string.Equals(kvp.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    value = kvp.Value;
                    return true;
                }
            }

            value = null;
            return false;
        }
    }
}
