using System;
using System.Collections;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace CampusNetGuard
{
    internal enum UpdateState { Unknown, Current, Available, Publishing, Conflict }

    internal sealed class UpdateCheckResult
    {
        public readonly ReleaseInfo Release;
        public readonly UpdateState State;
        public readonly UpdateTrace Trace;
        public bool HasUpdate { get { return State == UpdateState.Available; } }
        public string LatestVersion { get { return Release == null ? "" : Release.Version.ToString(); } }

        public UpdateCheckResult(UpdateState state, UpdateTrace trace, ReleaseInfo release = null)
        {
            State = state;
            Trace = trace;
            Release = release;
            trace.Add("检查", release == null ? null : release.Version, state.ToString());
        }

        public string Message
        {
            get
            {
                switch (State)
                {
                    case UpdateState.Current: return "当前已是最新版本（v" + AppMeta.CurrentVersion + "）。";
                    case UpdateState.Publishing: return "v" + LatestVersion + " 尚未发布完成，请稍后重试。";
                    case UpdateState.Conflict: return "v" + LatestVersion + " 的校验信息不一致，请核实发布页。";
                    default: return "暂时无法确认最新版本，请稍后重试或查看发布页。";
                }
            }
        }
    }

    // Nothing in a response can choose the executable's name or its destination URL.
    internal sealed class ReleaseInfo
    {
        public readonly Version Version;
        public readonly string Notes, Sha256;
        public readonly bool Ready;
        public string Tag { get { return "v" + Version; } }
        public string Page { get { return AppMeta.ReleasesPageUrl + "/tag/" + Tag; } }
        public string AssetName { get { return "CampusNetGuard-" + Tag + "-win.exe"; } }
        public string DownloadUrl { get { return AssetUrl(AssetName); } }
        public string ChecksumUrl { get { return AssetUrl("SHA256SUMS.txt"); } }

        private string AssetUrl(string file)
        {
            return AppMeta.ReleasesPageUrl + "/download/" + Tag + "/" + file;
        }

        private ReleaseInfo(Version version, string notes, string hash, bool ready)
        {
            Version = version;
            Notes = notes;
            Sha256 = hash;
            Ready = ready;
        }

        public ReleaseInfo WithHash(string hash)
        {
            return new ReleaseInfo(Version, Notes, hash, Ready);
        }

        public bool Conflicts(ReleaseInfo other)
        {
            return other != null && Version == other.Version && Sha256 != "" &&
                other.Sha256 != "" && Sha256 != other.Sha256;
        }

        private static string Field(Json data, string key)
        {
            object value;
            if (!data.TryGetValue(key, out value) || value == null) return "";
            if (!(value is string)) throw new FormatException();
            return (string)value;
        }

        private static bool Stable(Json data, string key, bool required)
        {
            object flag;
            return data.TryGetValue(key, out flag) ? Equals(false, flag) : !required;
        }

        internal static ReleaseInfo Parse(string body, bool api)
        {
            try
            {
                var json = new JavaScriptSerializer { RecursionLimit = 32 };
                Json data = json.DeserializeObject(body) as Json;
                if (data == null || !Stable(data, "draft", api) || !Stable(data, "prerelease", api)) return null;
                string tag = Field(data, api ? "tag_name" : "tag");
                Version v = UpdateChecker.ParseSemVer(tag);
                if (v == null || tag != "v" + v || ((!api || data.ContainsKey("version")) && Field(data, "version") != v.ToString()))
                    return null;
                string notes = Field(data, api ? "body" : "notes");
                var target = new ReleaseInfo(v, notes, "", false);
                if (!api)
                {
                    string hash = Field(data, "sha256");
                    if (Field(data, "asset_name") != target.AssetName || Field(data, "download_url") != target.DownloadUrl ||
                        Field(data, "checksum_url") != target.ChecksumUrl || Field(data, "release_url") != target.Page ||
                        !UpdateChecker.IsValidSha256Hex(hash)) return null;
                    return new ReleaseInfo(v, notes, hash.ToLowerInvariant(), true);
                }
                if (Field(data, "html_url") != target.Page) return null;
                if (!data.ContainsKey("assets") || !(data["assets"] is IList)) return target;
                bool exe = false, sums = false;
                string digest = "";
                foreach (object item in (IList)data["assets"])
                {
                    Json asset = item as Json;
                    if (asset == null) return null;
                    string name = Field(asset, "name");
                    if (name != target.AssetName && name != "SHA256SUMS.txt") continue;
                    if (Field(asset, "browser_download_url") != target.AssetUrl(name)) return null;
                    if (Field(asset, "state") != "uploaded" || Equals(0, asset.ContainsKey("size") ? asset["size"] : null))
                        return target;
                    if (name == target.AssetName)
                    {
                        if (exe) return null;
                        exe = true;
                        string raw = Field(asset, "digest");
                        digest = UpdateChecker.ParseAssetDigestSha256(raw);
                        if (raw != "" && digest == "") return null;
                    }
                    else
                    {
                        if (sums) return null;
                        sums = true;
                    }
                }
                return new ReleaseInfo(v, notes, digest, exe);
            }
            catch (Exception) { return null; }
        }
    }
}
