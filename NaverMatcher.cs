#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.IO.Compression;
using System.Threading.Tasks;
using OpenQA.Selenium;
using OpenQA.Selenium.Edge;
using OpenQA.Selenium.Chrome;
using OpenQA.Selenium.Support.UI;

namespace PlaceDB
{
    /// <summary>
    /// 마스킹된 db-land 데이터 → 실제 네이버 플레이스 자동 매칭
    /// Python 스크립트 로직을 C#으로 변환
    /// </summary>
    public class NaverMatcher : IDisposable
    {
        private IWebDriver? _driver;
        private static readonly Regex PhoneRe   = new(@"0\d{1,3}-\d{3,4}-\d{4}");
        private static readonly Regex DigitsRe  = new(@"[^0-9]");

        private static readonly string[] NameSels = {
            "span.YwYLL","span.AFbti","span.TYaxT",
            "span.place_bluelink","span.OXiLu"
        };
        private static readonly string[] LiSelsNorm = {
            "li.VLTHu","li.UEzoS","li[data-laim-exp-id]"
        };
        private static readonly string[] LiSelsSpec = { "li.FjwoY","li.PrYgL" };

        // ── 드라이버 경로 ──────────────────────────────────────────────
        private static readonly string DriverDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PlaceDB", "drivers");

        // ── 드라이버 초기화 (없으면 자동 다운로드) ─────────────────────
        public bool Init()
        {
            Directory.CreateDirectory(DriverDir);

            // Edge 시도
            if (TryInitEdge()) return true;
            // Chrome 시도
            if (TryInitChrome()) return true;
            return false;
        }

        private bool TryInitEdge()
        {
            try {
                // 1) 기존 드라이버로 시도
                var eo = BuildEdgeOptions();
                var svc = EdgeDriverService.CreateDefaultService(DriverDir);
                svc.HideCommandPromptWindow = true;
                _driver = new EdgeDriver(svc, eo);
                return true;
            } catch { }

            // 2) 드라이버 없음 → 설치 후 재시도
            try {
                if (!InstallEdgeDriver()) return false;
                var eo = BuildEdgeOptions();
                var svc = EdgeDriverService.CreateDefaultService(DriverDir);
                svc.HideCommandPromptWindow = true;
                _driver = new EdgeDriver(svc, eo);
                return true;
            } catch { return false; }
        }

        private bool TryInitChrome()
        {
            try {
                var co = BuildChromeOptions();
                var svc = ChromeDriverService.CreateDefaultService(DriverDir);
                svc.HideCommandPromptWindow = true;
                _driver = new ChromeDriver(svc, co);
                return true;
            } catch { }

            try {
                if (!InstallChromeDriver()) return false;
                var co = BuildChromeOptions();
                var svc = ChromeDriverService.CreateDefaultService(DriverDir);
                svc.HideCommandPromptWindow = true;
                _driver = new ChromeDriver(svc, co);
                return true;
            } catch { return false; }
        }

        private static EdgeOptions BuildEdgeOptions()
        {
            var eo = new EdgeOptions();
            eo.AddArgument("--no-sandbox");
            eo.AddArgument("--disable-dev-shm-usage");
            eo.AddArgument("--window-size=1400,900");
            eo.AddArgument("--headless=new");
            eo.AddArgument("--disable-gpu");
            eo.AddArgument("--disable-blink-features=AutomationControlled");
            eo.AddExcludedArgument("enable-logging");
            return eo;
        }

        private static ChromeOptions BuildChromeOptions()
        {
            var co = new ChromeOptions();
            co.AddArgument("--no-sandbox");
            co.AddArgument("--disable-dev-shm-usage");
            co.AddArgument("--window-size=1400,900");
            co.AddArgument("--headless=new");
            co.AddArgument("--disable-gpu");
            co.AddArgument("--disable-blink-features=AutomationControlled");
            return co;
        }

        // ── Edge 드라이버 자동 설치 ────────────────────────────────────
        private static bool InstallEdgeDriver()
        {
            try {
                // 현재 Edge 버전 읽기
                string edgePath = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe";
                if (!File.Exists(edgePath))
                    edgePath = @"C:\Program Files\Microsoft\Edge\Application\msedge.exe";
                if (!File.Exists(edgePath)) return false;

                var vi = System.Diagnostics.FileVersionInfo.GetVersionInfo(edgePath);
                string major = vi.FileMajorPart.ToString();

                // EdgeDriver 다운로드
                string url = $"https://msedgedriver.azureedge.net/{vi.FileVersion}/edgedriver_win64.zip";
                string zipPath = Path.Combine(DriverDir, "edgedriver.zip");

                using var http = new System.Net.Http.HttpClient();
                http.Timeout = TimeSpan.FromSeconds(60);
                var bytes = http.GetByteArrayAsync(url).GetAwaiter().GetResult();
                File.WriteAllBytes(zipPath, bytes);

                System.IO.Compression.ZipFile.ExtractToDirectory(zipPath, DriverDir, true);
                File.Delete(zipPath);
                return File.Exists(Path.Combine(DriverDir, "msedgedriver.exe"));
            } catch { return false; }
        }

        // ── Chrome 드라이버 자동 설치 ──────────────────────────────────
        private static bool InstallChromeDriver()
        {
            try {
                // Chrome 버전 확인
                string[] chromePaths = {
                    @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                    @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
                };
                string? chromePath = chromePaths.FirstOrDefault(File.Exists);
                if (chromePath == null) return false;

                var vi = System.Diagnostics.FileVersionInfo.GetVersionInfo(chromePath);
                int major = vi.FileMajorPart;

                using var http = new System.Net.Http.HttpClient();
                http.Timeout = TimeSpan.FromSeconds(60);

                // Chrome 115+ 새 API
                string apiUrl = $"https://googlechromelabs.github.io/chrome-for-testing/known-good-versions-with-downloads.json";
                string json = http.GetStringAsync(apiUrl).GetAwaiter().GetResult();
                using var doc = System.Text.Json.JsonDocument.Parse(json);

                string? driverUrl = null;
                foreach (var ver in doc.RootElement.GetProperty("versions").EnumerateArray()) {
                    string v = ver.GetProperty("version").GetString() ?? "";
                    if (!v.StartsWith($"{major}.")) continue;
                    try {
                        foreach (var dl in ver.GetProperty("downloads").GetProperty("chromedriver").EnumerateArray()) {
                            if (dl.GetProperty("platform").GetString() == "win64") {
                                driverUrl = dl.GetProperty("url").GetString();
                                break;
                            }
                        }
                        if (driverUrl != null) break;
                    } catch { }
                }

                if (driverUrl == null) return false;

                string zipPath = Path.Combine(DriverDir, "chromedriver.zip");
                var bytes = http.GetByteArrayAsync(driverUrl).GetAwaiter().GetResult();
                File.WriteAllBytes(zipPath, bytes);
                System.IO.Compression.ZipFile.ExtractToDirectory(zipPath, DriverDir, true);
                File.Delete(zipPath);

                // zip 내부 폴더에서 exe 이동
                var exeFiles = Directory.GetFiles(DriverDir, "chromedriver.exe", SearchOption.AllDirectories);
                if (exeFiles.Length > 0 && exeFiles[0] != Path.Combine(DriverDir, "chromedriver.exe"))
                    File.Copy(exeFiles[0], Path.Combine(DriverDir, "chromedriver.exe"), true);

                return File.Exists(Path.Combine(DriverDir, "chromedriver.exe"));
            } catch { return false; }
        }

        // ── 공개 매칭 API (최대 2회 시도) ─────────────────────────────
        public MatchResult? Match(string addr, string biz, string nameMasked, string phoneMasked)
        {
            if (_driver == null) return null;
            // 1차 시도
            var r = MatchOnce(addr, biz, nameMasked, phoneMasked);
            if (r != null) return r;
            // 실패 시 2초 대기 후 2차 시도 (카테고리로도 검색)
            Thread.Sleep(2000);
            return MatchOnce(addr, biz, nameMasked, phoneMasked, retry: true);
        }

        private MatchResult? MatchOnce(string addr, string biz, string nameMasked, string phoneMasked, bool retry = false)
        {
            if (_driver == null) return null;
            string normPhone = Norm(phoneMasked);
            string last4 = normPhone.Length >= 4 ? normPhone[^4..] : normPhone;
            if (last4.Length < 4) return null;

            var vp = ExtractVisibleParts(nameMasked);
            // retry 시 마스킹 앞부분만으로 검색 (더 넓은 검색)
            string searchBiz = retry && vp.Count > 0 ? vp[0] : biz;
            var (itemNames, liSel) = LoadItems(addr, searchBiz);
            if (itemNames.Count == 0 || liSel == null) return null;

            var filtered = itemNames
                .Select((kv, i) => (i, kv.Key, kv.Value))
                .Where(x => NameMatches(x.Key, vp))
                .ToList();

            string searchUrl = $"https://map.naver.com/p/search/{Uri.EscapeDataString($"{addr} {biz}")}";

            foreach (var (oidx, iname, _) in filtered) {
                try {
                    _driver.SwitchTo().DefaultContent();
                    _driver.Navigate().GoToUrl(searchUrl);
                    Thread.Sleep(3000);
                    if (!SwitchIframe("searchIframe")) continue;
                    Thread.Sleep(2000);

                    string curSel = liSel;
                    for (int t = 0; t < oidx + 5; t++) {
                        var now2 = _driver.FindElements(By.CssSelector(curSel));
                        if (now2.Count > oidx) break;
                        if (now2.Count > 0)
                            ((IJavaScriptExecutor)_driver).ExecuteScript("arguments[0].scrollIntoView();", now2[^1]);
                        Thread.Sleep(1000);
                    }

                    var items = _driver.FindElements(By.CssSelector(curSel));
                    if (oidx >= items.Count) continue;

                    ClickItemLink(items[oidx]);
                    string? placeId = WaitForPlaceUrl(8);
                    if (placeId == null) continue;

                    string phone = GetPhoneFromPcmap(placeId);
                    string normResult = Norm(phone);
                    if (!string.IsNullOrEmpty(phone) && (normResult.EndsWith(last4) ||
                        // last4가 번호 중간에 있는 경우도 허용 (일부 번호 표시 방식 대응)
                        (last4.Length >= 4 && normResult.Contains(last4)))) {
                        string realName = GetPlaceName().Let(n => string.IsNullOrEmpty(n) ? iname : n);
                        return new MatchResult {
                            RealName = realName,
                            RealPhone = phone,
                            PlaceUrl  = $"https://pcmap.place.naver.com/place/{placeId}"
                        };
                    }
                } catch { }
            }
            return null;
        }

        // ── 내부 구현 ──────────────────────────────────────────────────
        private static string Norm(string? s) => DigitsRe.Replace(s ?? "", "");

        private static List<string> ExtractVisibleParts(string masked) =>
            Regex.Split(masked, @"\*+")
                 .Select(p => p.Trim())
                 .Where(p => p.Length > 0)
                 .ToList();

        private static bool NameMatches(string name, List<string> vp)
        {
            if (vp.Count == 0) return true;
            string s = name.ToLower();
            int pos = 0;
            foreach (var part in vp) {
                int idx = s.IndexOf(part.ToLower(), pos, StringComparison.Ordinal);
                if (idx == -1) return false;
                pos = idx + part.Length;
            }
            return true;
        }

        private bool SwitchIframe(string id, int timeout = 8)
        {
            _driver!.SwitchTo().DefaultContent();
            try {
                new WebDriverWait(_driver, TimeSpan.FromSeconds(timeout))
                    .Until(d => {
                        try { d.SwitchTo().Frame(d.FindElement(By.Id(id))); return true; }
                        catch { return false; }
                    });
                return true;
            } catch { return false; }
        }

        private string GetItemName(IWebElement item)
        {
            foreach (var sel in NameSels) {
                try {
                    var el = item.FindElement(By.CssSelector(sel));
                    string n = el.Text.Trim();
                    if (n.Length >= 2 && !n.All(char.IsDigit)) return n;
                } catch { }
            }
            return "";
        }

        private string? FindLiSel()
        {
            foreach (var sel in LiSelsNorm.Concat(LiSelsSpec)) {
                var items = _driver!.FindElements(By.CssSelector(sel))
                                    .Where(x => x.Text.Trim().Length > 3).ToList();
                if (items.Count > 0) return sel;
            }
            return null;
        }

        private void ScrollLoad(string liSel)
        {
            int prev = 0, noChange = 0;
            for (int i = 0; i < 60; i++) {
                var items = _driver!.FindElements(By.CssSelector(liSel));
                if (items.Count > 0) {
                    try { ((IJavaScriptExecutor)_driver).ExecuteScript("arguments[0].scrollIntoView();", items[^1]); } catch { }
                }
                Thread.Sleep(1000);
                int cur = _driver.FindElements(By.CssSelector(liSel)).Count;
                noChange = (cur == prev) ? noChange + 1 : 0;
                if (noChange >= 3) break;
                prev = cur;
            }
        }

        private (List<KeyValuePair<string, IWebElement>> items, string? liSel) LoadItems(string addr, string biz)
        {
            string url = $"https://map.naver.com/p/search/{Uri.EscapeDataString($"{addr} {biz}")}";
            _driver!.SwitchTo().DefaultContent();
            _driver.Navigate().GoToUrl(url);
            Thread.Sleep(3000);
            if (!SwitchIframe("searchIframe"))
                return (new(), null);
            Thread.Sleep(2000);
            string? liSel = FindLiSel();
            if (liSel == null) return (new(), null);
            ScrollLoad(liSel);
            var all = _driver.FindElements(By.CssSelector(liSel));
            return (all.Select(li => KeyValuePair.Create(GetItemName(li), li)).ToList(), liSel);
        }

        private void ClickItemLink(IWebElement item)
        {
            foreach (var sel in NameSels) {
                try {
                    var el = item.FindElement(By.CssSelector(sel));
                    var a  = el.FindElement(By.XPath("ancestor::a[1]"));
                    ((IJavaScriptExecutor)_driver!).ExecuteScript("arguments[0].click();", a);
                    return;
                } catch { }
            }
            foreach (var sel in new[]{"a.U70Fj","a[class*='U70F']","a.o3F5T"}) {
                try {
                    var a = item.FindElement(By.CssSelector(sel));
                    ((IJavaScriptExecutor)_driver!).ExecuteScript("arguments[0].click();", a);
                    return;
                } catch { }
            }
            try { ((IJavaScriptExecutor)_driver!).ExecuteScript("arguments[0].click();", item); } catch { }
        }

        private string? WaitForPlaceUrl(int timeout)
        {
            DateTime end = DateTime.Now.AddSeconds(timeout);
            while (DateTime.Now < end) {
                string cur = _driver!.Url;
                var m = Regex.Match(cur, @"/place/(\d+)");
                if (m.Success) return m.Groups[1].Value;
                Thread.Sleep(300);
            }
            return null;
        }

        private string GetPhoneFromPcmap(string placeId)
        {
            _driver!.SwitchTo().DefaultContent();
            _driver.Navigate().GoToUrl($"https://pcmap.place.naver.com/place/{placeId}/home");
            Thread.Sleep(3000);

            // 1) 0507/지역번호 바로 읽기
            try {
                string body = _driver.FindElement(By.TagName("body")).Text;
                foreach (var p in PhoneRe.Matches(body).Select(m => m.Value)) {
                    if (!p.StartsWith("010")) return p;
                }
            } catch { }

            // 2) 전화번호 보기 버튼 클릭
            bool clicked = false;
            try {
                var btn = new WebDriverWait(_driver, TimeSpan.FromSeconds(5))
                    .Until(d => d.FindElement(By.CssSelector("a.8Ff3H")));
                ((IJavaScriptExecutor)_driver).ExecuteScript("arguments[0].click();", btn);
                clicked = true;
                Thread.Sleep(2000);
            } catch { }

            if (!clicked) {
                try {
                    var els = _driver.FindElements(By.XPath("//*[contains(text(),'전화번호 보기')]"));
                    if (els.Count > 0) {
                        ((IJavaScriptExecutor)_driver).ExecuteScript("arguments[0].click();", els[0]);
                        clicked = true;
                        Thread.Sleep(2000);
                    }
                } catch { }
            }

            if (!clicked) {
                try {
                    foreach (var b in _driver.FindElements(By.CssSelector("a[role='button'],button"))) {
                        if (b.Text.Contains("전화")) {
                            ((IJavaScriptExecutor)_driver).ExecuteScript("arguments[0].click();", b);
                            Thread.Sleep(2000);
                            break;
                        }
                    }
                } catch { }
            }

            // 3) em/tel 링크에서 번호 읽기
            foreach (var sel in new[]{
                "div.J7eF_ em","div[class*='J7eF'] em","div[class*='_YI7T'] em",
                "div[class*='kH0zp'] em","em","a[href^='tel:']"
            }) {
                try {
                    foreach (var el in _driver.FindElements(By.CssSelector(sel))) {
                        string? href = el.GetAttribute("href");
                        if (href?.StartsWith("tel:") == true) return href.Replace("tel:", "").Trim();
                        var m = PhoneRe.Match(el.Text);
                        if (m.Success) return m.Value;
                    }
                } catch { }
            }

            // 4) 최후 body 전체
            try {
                var phones = PhoneRe.Matches(_driver.FindElement(By.TagName("body")).Text);
                if (phones.Count > 0) return phones[0].Value;
            } catch { }
            return "";
        }

        private string GetPlaceName()
        {
            foreach (var sel in new[]{"h2.GHAhA","span.GHAhA","span.GHAhO","h2"}) {
                try {
                    string n = _driver!.FindElement(By.CssSelector(sel)).Text.Trim();
                    if (n.Length > 1) return n;
                } catch { }
            }
            return "";
        }

        public void Dispose() { try { _driver?.Quit(); } catch { } }
    }

    public class MatchResult
    {
        public string RealName  { get; set; } = "";
        public string RealPhone { get; set; } = "";
        public string PlaceUrl  { get; set; } = "";
    }

    // C# 편의 확장
    internal static class Ext
    {
        public static T Let<T>(this T v, Func<T, T> f) => f(v);
    }
}