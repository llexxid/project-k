using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Scripts.Core
{
    // 일반 갱신에서는 카탈로그만 바뀔 수 있다. 거래 원문에는 이 값을 넣지 않는다.
    public static class ContentVersion
    {
        public const string FileName = "content-version.json";

        public static string Read(string json, string catalogHash, IReadOnlyList<int> registered)
        {
            var manifest = JObject.Parse(json);
            var version = (string)manifest["contentVersion"];
            if (!Guid.TryParseExact(version, "N", out var id) || id == Guid.Empty ||
                string.IsNullOrEmpty(catalogHash) || catalogHash.Length != 32 || !catalogHash.All(Uri.IsHexDigit) ||
                (string)manifest["catalogHash"] != catalogHash || manifest["mageIds"] is not JArray skills ||
                skills.Count == 0 || skills.Count != registered.Count ||
                skills.Any(t => t.Type != JTokenType.Integer) || !skills.Values<int>().SequenceEqual(registered))
                throw new RemoteContentStartupException(true);
            return version;
        }
    }
}
