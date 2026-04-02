#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using SysFont = System.Drawing.Font;
// Selenium은 NuGet: Selenium.WebDriver 설치 필요

namespace PlaceDB
{
    // ════════════════════════════════════════════════════════════════════
    //  데이터 모델
    // ════════════════════════════════════════════════════════════════════
    public class PlaceEntry
    {
        public string CollectedAt   { get; set; } = "";
        public string Category      { get; set; } = "";
        public string DetailType    { get; set; } = "";
        public string NameMasked    { get; set; } = "";
        public string PhoneMasked   { get; set; } = "";
        public string AddressMasked { get; set; } = "";
        public string CallStatus    { get; set; } = "미연결";
        public string Memo          { get; set; } = "";
        public string UniqueKey     { get; set; } = ""; // 중복 방지용
        // ── 네이버 플레이스 매칭 결과 ──
        public string RealName      { get; set; } = "";
        public string RealPhone     { get; set; } = "";
        public string PlaceUrl      { get; set; } = "";
        public string MatchStatus   { get; set; } = "대기"; // 대기/매칭중/성공/실패
    }

    // ════════════════════════════════════════════════════════════════════
    //  메인 폼
    // ════════════════════════════════════════════════════════════════════
    public partial class Form2_PlaceDB : Form
    {
        // ── 상수 ──────────────────────────────────────────────────────
        private const string TARGET_URL  = "https://db-land.kr/archive/place";
        private const int    POLL_SEC    = 60;   // 수집 주기 (초)
        private const int    MAX_ROWS    = 500;  // 최대 보관 건수
        private const int    AUTO_DEL   = 100;  // 초과 시 삭제 건수

        private static readonly string DataPath = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "place_data.json");
        private static readonly string CfgPath  = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "place_cfg.json");

        private static readonly HttpClient Http = new HttpClient {
            Timeout = TimeSpan.FromSeconds(20)
        };

        // ── db-land.kr JSON API용 세션 클라이언트 ──────────────────
        private static readonly HttpClientHandler _cookieHandler = new HttpClientHandler { UseCookies=true };
        private static readonly HttpClient _http = new HttpClient(_cookieHandler){ Timeout=TimeSpan.FromSeconds(30) };
        private static bool _sessionReady = false;

        private async Task EnsureSessionAsync()
        {
            if (_sessionReady) return;
            try {
                _http.DefaultRequestHeaders.Clear();
                _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120.0.0.0 Safari/537.36");
                _http.DefaultRequestHeaders.TryAddWithoutValidation("Accept",
                    "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
                await _http.GetAsync(TARGET_URL);
                _sessionReady = true;
            } catch { }
        }

        // ── 사용자 정보 ──────────────────────────────────────────────
        private readonly string _userId, _nick, _licType, _endAt;
        private readonly bool   _isLifetime;

        // ── 상태 ─────────────────────────────────────────────────────
        private List<PlaceEntry> _data    = new();
        private HashSet<string>  _keys    = new(); // UniqueKey 중복 방지
        private System.Windows.Forms.Timer? _timer;
        private bool  _collecting         = false;
        private NaverMatcher?    _matcher = null;
        private bool  _matcherReady       = false;
        private int   _curTab             = 0;
        private int   _pollSec            = POLL_SEC;

        // ── 컬러 ─────────────────────────────────────────────────────
        private static readonly Color C_BG   = Color.FromArgb(245, 247, 250);
        private static readonly Color C_BG2  = Color.FromArgb(255, 255, 255);
        private static readonly Color C_BG3  = Color.FromArgb(241, 245, 249);
        private static readonly Color C_HDR   = Color.FromArgb(17,  24,  39);
        private static readonly Color C_HDR2  = Color.FromArgb(31,  41,  55);
        private static readonly Color C_HLIGHT = Color.FromArgb(239, 246, 255);  // 파란 헤더
        private static readonly Color C_ACC  = Color.FromArgb(59,  130, 246);
        private static readonly Color C_GRN  = Color.FromArgb(16,  185, 129);
        private static readonly Color C_RED  = Color.FromArgb(220, 38,  38);
        private static readonly Color C_ORG  = Color.FromArgb(234, 88,  12);
        private static readonly Color C_YEL  = Color.FromArgb(217, 119, 6);
        private static readonly Color C_TXT  = Color.FromArgb(15,  23,  42);
        private static readonly Color C_DIM  = Color.FromArgb(100, 116, 139);
        private static readonly Color C_BRD  = Color.FromArgb(226, 232, 240);
        private static readonly Color C_DARK = Color.FromArgb(30,  41,  59);

        // ── UI ────────────────────────────────────────────────────────
        private Panel   pnlHdr=null!, pnlBody=null!, pnlSide=null!;
        private Panel   pnlLive=null!, pnlStat=null!, pnlCfg=null!;
        private Button[] navBtns = null!;
        private Label   lblStatus=null!, lblTotal=null!, lblToday=null!,
                        lblLastPoll=null!, lblNextPoll=null!;
        private DataGridView dgv = null!;
        private NotifyIcon   tray = null!;
        private TextBox  txtSearch=null!;
        private ComboBox cmbCat=null!;
        private DateTimePicker dtpFrom=null!, dtpTo=null!;
        private CheckBox chkDate=null!;
        private NumericUpDown nudInterval=null!;
        private Label   lblCfgMsg=null!;
        private System.Windows.Forms.Timer? _countdownTimer;
        private int _countdown = 0;

        // ════════════════════════════════════════════════════════════════
        public Form2_PlaceDB(string userId, string nick, string licType,
                              bool isLifetime, string endAt)
        {
            _userId=userId; _nick=nick; _licType=licType;
            _isLifetime=isLifetime; _endAt=endAt;
            InitializeComponent();
            LoadCfg();
            BuildUI();
            this.Load  += OnLoaded;
            this.Resize += (s,e) => DoLayout();
        }
        public Form2_PlaceDB() : this("test","테스터","lifetime",true,"") {}
        private void Form2_Load(object? s, EventArgs e) {}

        private void OnLoaded(object? s, EventArgs e)
        {
            DoLayout();
            SwitchTab(0);
            LoadLocalData();
            RefreshGrid();
            StartTimer();
            // 네이버 매처 백그라운드 초기화
            Task.Run(() => {
                _matcher = new NaverMatcher();
                _matcherReady = _matcher.Init();
                if (!_matcherReady) {
                    SetStatus("⚠ 브라우저 드라이버 없음 - 매칭 비활성", C_ORG);
                }
            });
        }

        // ════════════════════════════════════════════════════════════════
        //  설정
        // ════════════════════════════════════════════════════════════════
        private void LoadCfg()
        {
            try {
                if(!File.Exists(CfgPath)) return;
                var j = JsonDocument.Parse(File.ReadAllText(CfgPath)).RootElement;
                if(j.TryGetProperty("poll_sec", out var ps)) _pollSec = ps.GetInt32();
            } catch {}
        }
        private void SaveCfg()
        {
            try {
                File.WriteAllText(CfgPath,
                    JsonSerializer.Serialize(new{ poll_sec=_pollSec },
                    new JsonSerializerOptions{WriteIndented=true}));
            } catch {}
        }

        // ════════════════════════════════════════════════════════════════
        //  로컬 데이터
        // ════════════════════════════════════════════════════════════════
        private void LoadLocalData()
        {
            try {
                if(!File.Exists(DataPath)) return;
                var list = JsonSerializer.Deserialize<List<PlaceEntry>>(
                    File.ReadAllText(DataPath));
                if(list!=null) {
                    _data = list;
                    _keys = _data.Select(x=>x.UniqueKey).ToHashSet();
                }
            } catch {}
        }

        private void SaveLocalData()
        {
            try {
                File.WriteAllText(DataPath,
                    JsonSerializer.Serialize(_data,
                    new JsonSerializerOptions{WriteIndented=false}));
            } catch {}
        }

        // ════════════════════════════════════════════════════════════════
        //  타이머 & 수집
        // ════════════════════════════════════════════════════════════════
        private void StartTimer()
        {
            // 즉시 1회 수집
            _ = CollectAsync();

            // 주기 타이머
            _timer = new System.Windows.Forms.Timer { Interval = _pollSec * 1000 };
            _timer.Tick += async (s,e) => await CollectAsync();
            _timer.Start();

            // 카운트다운 타이머 (1초마다 UI 업데이트)
            _countdown = _pollSec;
            _countdownTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _countdownTimer.Tick += (s,e) => {
                _countdown--;
                if(_countdown < 0) _countdown = _pollSec;
                if(lblNextPoll!=null)
                    lblNextPoll.Text = $"다음 수집: {_countdown}초 후";
            };
            _countdownTimer.Start();
        }

        private async Task CollectAsync()
        {
            if(_collecting) return;
            _collecting = true;
            _countdown  = _pollSec;
            SetStatus("수집 중…", C_YEL);
            try {
                // ── db-land.kr 스크래핑 ───────────────────────────────
                Http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120.0.0.0 Safari/537.36");
                Http.DefaultRequestHeaders.TryAddWithoutValidation("Referer",
                    "https://db-land.kr/");

                // ── 세션 쿠키 획득 ──────────────────────────────────
                await EnsureSessionAsync();

                // ── db-land.kr JSON API 호출 ─────────────────────────
                var postData = new FormUrlEncodedContent(new[] {
                    new KeyValuePair<string,string>("type",         "place"),
                    new KeyValuePair<string,string>("sch_ca_id",    ""),
                    new KeyValuePair<string,string>("itemsPerPage", "15"),
                    new KeyValuePair<string,string>("currentPage",  "1"),
                });
                _http.DefaultRequestHeaders.Remove("Referer");
                _http.DefaultRequestHeaders.TryAddWithoutValidation("Referer", TARGET_URL);
                _http.DefaultRequestHeaders.Remove("Origin");
                _http.DefaultRequestHeaders.TryAddWithoutValidation("Origin", "https://db-land.kr");
                _http.DefaultRequestHeaders.Remove("X-Requested-With");
                _http.DefaultRequestHeaders.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");

                var apiResp = await _http.PostAsync(
                    "https://db-land.kr/archive/proc/get_list.php", postData);
                string json = await apiResp.Content.ReadAsStringAsync();
                var newItems = ParseJson(json);

                if(newItems.Count > 0) {
                    _data.InsertRange(0, newItems);
                    foreach(var it in newItems) _keys.Add(it.UniqueKey);

                    // 500건 초과 시 오래된 것부터 100건 삭제
                    if(_data.Count > MAX_ROWS) {
                        int remove = _data.Count - MAX_ROWS + AUTO_DEL;
                        if(remove > 0) _data.RemoveRange(_data.Count - remove, remove);
                    }

                    SaveLocalData();

                    this.Invoke(() => {
                        RefreshGrid();
                        UpdateCounts();
                        tray.ShowBalloonTip(3000, "신규 DB 수집",
                            $"{newItems.Count}개 신규 업체가 수집되었습니다.", ToolTipIcon.Info);
                    });
                    SetStatus($"수집 완료 (+{newItems.Count}건)", C_GRN);

                    // ★ 네이버 플레이스 자동 매칭 (백그라운드)
                    if (_matcherReady && _matcher != null) {
                        var toMatch = new List<PlaceEntry>(newItems);
                        _ = Task.Run(() => RunMatchingBatch(toMatch));
                    }
                } else {
                    SetStatus("최신 상태 (신규 없음)", C_GRN);
                }
            } catch(Exception ex) {
                SetStatus("수집 실패: " + ex.Message[..Math.Min(40, ex.Message.Length)], C_RED);
            } finally {
                _collecting = false;
                this.Invoke(() => {
                    if(lblLastPoll!=null)
                        lblLastPoll.Text = "마지막 수집: " + DateTime.Now.ToString("HH:mm:ss");
                });
            }
        }

        // ════════════════════════════════════════════════════════════════
        //  JSON API 파싱 (db-land.kr get_list.php 응답)
        // ════════════════════════════════════════════════════════════════
        private List<PlaceEntry> ParseJson(string json)
        {
            var result = new List<PlaceEntry>();
            try {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("data", out var dataArr)) return result;

                foreach (var item in dataArr.EnumerateArray()) {
                    try {
                        string ca1      = item.TryGetProperty("ca1",      out var v1) ? v1.GetString()??"" : "";
                        string caDetail = item.TryGetProperty("ca_detail", out var v2) ? v2.GetString()??"" : "";
                        string company  = item.TryGetProperty("company",   out var v3) ? v3.GetString()??"" : "";
                        string tel      = item.TryGetProperty("tel",       out var v4) ? v4.GetString()??"" : "";
                        string phone    = item.TryGetProperty("phone",     out var v5) ? v5.GetString()??"" : "";
                        string address  = item.TryGetProperty("address",   out var v6) ? v6.GetString()??"" : "";
                        string regTime  = item.TryGetProperty("reg_time",  out var v7) ? v7.GetString()??"" : "";

                        string collectedAt = "";
                        if (long.TryParse(regTime, out long unixTs))
                            collectedAt = DateTimeOffset.FromUnixTimeSeconds(unixTs)
                                .ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

                        string phoneNum  = !string.IsNullOrEmpty(tel) ? tel : phone;
                        string addrShort = address.Length > 20 ? address[..20] : address;
                        string uniqueKey = (company + phoneNum + addrShort).GetHashCode().ToString();

                        if (_keys.Contains(uniqueKey)) continue;

                        result.Add(new PlaceEntry {
                            CollectedAt   = collectedAt,
                            Category      = ca1,
                            DetailType    = caDetail,
                            NameMasked    = company,
                            PhoneMasked   = phoneNum,
                            AddressMasked = address,
                            UniqueKey     = uniqueKey,
                            CallStatus    = "미연결",
                            MatchStatus   = "대기",
                        });
                    } catch { }
                }
            } catch { }
            return result;
        }

        // ════════════════════════════════════════════════════════════════
        //  네이버 플레이스 자동 매칭 배치
        // ════════════════════════════════════════════════════════════════
        private void RunMatchingBatch(List<PlaceEntry> entries)
        {
            if (_matcher == null) return;
            int total = entries.Count;
            for (int i = 0; i < total; i++) {
                var e = entries[i];
                SetStatus($"매칭 중 ({i+1}/{total}): {e.NameMasked}", C_YEL);

                // DB에서 해당 엔트리 찾기 (아직 있는지 확인)
                PlaceEntry? target = null;
                lock (_data) {
                    target = _data.FirstOrDefault(x => x.UniqueKey == e.UniqueKey);
                    if (target != null) target.MatchStatus = "매칭중";
                }
                if (target == null) continue;

                this.Invoke(() => RefreshGridRow(target));

                try {
                    // 주소에서 행정구역 추출 (****이후 제거)
                    string addrClean = Regex.Replace(e.AddressMasked, @"\s*\*+.*", "").Trim();

                    var result = _matcher.Match(addrClean, e.DetailType, e.NameMasked, e.PhoneMasked);
                    lock (_data) {
                        if (target != null) {
                            if (result != null) {
                                target.RealName    = result.RealName;
                                target.RealPhone   = result.RealPhone;
                                target.PlaceUrl    = result.PlaceUrl;
                                target.MatchStatus = "성공";
                            } else {
                                target.MatchStatus = "실패";
                            }
                        }
                    }
                } catch {
                    lock (_data) { if (target != null) target.MatchStatus = "실패"; }
                }

                this.Invoke(() => {
                    RefreshGridRow(target!);
                    SaveLocalData();
                });
            }
            SetStatus($"매칭 완료 ({total}건)", C_GRN);
        }

        private void RefreshGridRow(PlaceEntry entry)
        {
            foreach (DataGridViewRow row in dgv.Rows) {
                if (row.Tag is PlaceEntry e && e.UniqueKey == entry.UniqueKey) {
                    row.Cells["nm"].Value     = entry.RealName.Length > 0 ? entry.RealName : entry.NameMasked;
                    row.Cells["ph"].Value     = entry.RealPhone.Length > 0 ? entry.RealPhone : entry.PhoneMasked;
                    if (dgv.Columns.Contains("placeurl") && entry.PlaceUrl.Length > 0)
                        row.Cells["placeurl"].Value = "🔗";
                    // 매칭 성공 시 행 색상
                    if (entry.MatchStatus == "성공") {
                        row.DefaultCellStyle.BackColor = System.Drawing.Color.FromArgb(240, 253, 244);
                        row.DefaultCellStyle.SelectionBackColor = System.Drawing.Color.FromArgb(209, 250, 229);
                    }
                    break;
                }
            }
        }

        // ════════════════════════════════════════════════════════════════
        //  HTML 파싱 (레거시)
        // ════════════════════════════════════════════════════════════════
        private List<PlaceEntry> ParseHtml(string html)
        {
            var result = new List<PlaceEntry>();
            try {
                // <tbody> 추출
                var tbodyMatch = Regex.Match(html, @"<tbody[^>]*>([\s\S]*?)</tbody>",
                    RegexOptions.IgnoreCase);
                if(!tbodyMatch.Success) return result;

                string tbody = tbodyMatch.Groups[1].Value;

                // <tr> 행 추출
                var rows = Regex.Matches(tbody, @"<tr[^>]*>([\s\S]*?)</tr>",
                    RegexOptions.IgnoreCase);

                foreach(Match row in rows) {
                    try {
                        var tds = Regex.Matches(row.Groups[1].Value,
                            @"<td[^>]*>([\s\S]*?)</td>", RegexOptions.IgnoreCase);
                        if(tds.Count < 5) continue;

                        string GetTd(int i) => tds.Count > i
                            ? StripTags(tds[i].Groups[1].Value).Trim() : "";

                        string collectedAt  = GetTd(0);
                        string catRaw       = GetTd(1);
                        string detailType   = GetTd(2);
                        string nameMasked   = GetTd(3);

                        // 전화번호 (유선/휴대)
                        string phone = "";
                        for(int ci=4; ci<Math.Min(tds.Count,7); ci++) {
                            string t = GetTd(ci);
                            if(!string.IsNullOrEmpty(t) && Regex.IsMatch(t, @"\d")) {
                                phone = t; break;
                            }
                        }

                        // 주소 (마지막 td)
                        string address = GetTd(tds.Count - 1);

                        // 분류 파싱 (여러 줄)
                        var catLines = catRaw.Split('\n',
                            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                        string category = catLines.Length > 0 ? catLines[0] : "";

                        // 중복 키
                        string key = phone + address[..Math.Min(address.Length, 20)];
                        if(string.IsNullOrWhiteSpace(key) || _keys.Contains(key)) continue;

                        // 날짜 파싱
                        if(!DateTime.TryParse(collectedAt, out var dt))
                            dt = DateTime.Now;

                        result.Add(new PlaceEntry {
                            CollectedAt   = dt.ToString("yyyy-MM-dd HH:mm:ss"),
                            Category      = category,
                            DetailType    = detailType,
                            NameMasked    = nameMasked,
                            PhoneMasked   = phone,
                            AddressMasked = address,
                            UniqueKey     = key,
                            CallStatus    = "미연결",
                            Memo          = ""
                        });
                    } catch { }
                }
            } catch { }
            return result;
        }

        private static string StripTags(string html)
        {
            // img/icon 태그 제거 후 텍스트만 추출
            string s = Regex.Replace(html, @"<[^>]+>", " ");
            s = System.Net.WebUtility.HtmlDecode(s);
            s = Regex.Replace(s, @"\s+", " ");
            return s.Trim();
        }

        // ════════════════════════════════════════════════════════════════
        //  그리드
        // ════════════════════════════════════════════════════════════════
        private void BuildGrid()
        {
            dgv = new DataGridView {
                Dock=DockStyle.Fill, BackgroundColor=C_BG2,
                BorderStyle=BorderStyle.None, GridColor=C_BRD,
                RowHeadersVisible=false, AllowUserToAddRows=false,
                AllowUserToResizeRows=false,
                SelectionMode=DataGridViewSelectionMode.FullRowSelect,
                MultiSelect=true,
                ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                ColumnHeadersHeight=40, RowTemplate={Height=38},
                Font=new SysFont("맑은 고딕",9), ReadOnly=false, CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal,
                ClipboardCopyMode=DataGridViewClipboardCopyMode.EnableAlwaysIncludeHeaderText
            };
            dgv.ColumnHeadersDefaultCellStyle.BackColor  = C_HDR;
            dgv.ColumnHeadersDefaultCellStyle.ForeColor  = Color.White;
            dgv.ColumnHeadersDefaultCellStyle.Font = new SysFont("맑은 고딕",9,FontStyle.Bold);
            dgv.DefaultCellStyle.SelectionBackColor = Color.FromArgb(219,234,254);
            dgv.DefaultCellStyle.SelectionForeColor = C_TXT;
            // AlternatingRows 제거 - 버튼 컬럼 색상 통일
            dgv.EnableHeadersVisualStyles = false;

            // 체크박스
            dgv.Columns.Add(new DataGridViewCheckBoxColumn {
                HeaderText="", Name="chk", Width=32,
                Resizable=DataGridViewTriState.False });
            // 번호
            dgv.Columns.Add(Col("번호",   "no",   45,  true, DataGridViewContentAlignment.MiddleCenter));
            // 수집일시
            dgv.Columns.Add(Col("수집일시", "at",  125));
            // 분류
            dgv.Columns.Add(Col("분류",   "cat",   75));
            // 상세업종
            dgv.Columns.Add(Col("상세업종","dt",   95));
            // 업체명(마스킹)
            dgv.Columns.Add(Col("업체명",  "nm",  150));
            // 전화번호
            dgv.Columns.Add(Col("전화번호","ph",  130));
            // 주소
            dgv.Columns.Add(Col("주소",   "addr", 220));
            // 통화상태 - 클릭으로 변경
            dgv.Columns.Add(new DataGridViewTextBoxColumn {
                HeaderText="상태", Name="status", Width=68, ReadOnly=true,
                DefaultCellStyle={ Alignment=DataGridViewContentAlignment.MiddleCenter,
                    Font=new SysFont("맑은 고딕",8,FontStyle.Bold) }
            });
            // 플레이스링크
            dgv.Columns.Add(new DataGridViewButtonColumn {
                HeaderText="플레이스", Name="placeurl", Width=65, FlatStyle=FlatStyle.Flat,
                DefaultCellStyle={ BackColor=System.Drawing.Color.FromArgb(5,150,105), ForeColor=System.Drawing.Color.White,
                    Font=new SysFont("맑은 고딕",8,FontStyle.Bold),
                    Alignment=DataGridViewContentAlignment.MiddleCenter }
            });
            // 메모
            dgv.Columns.Add(Col("메모","memo",180,false));
            // 저장
            dgv.Columns.Add(new DataGridViewButtonColumn {
                HeaderText="저장", Name="save", Width=52, FlatStyle=FlatStyle.Flat,
                DefaultCellStyle={ BackColor=Color.FromArgb(37,99,235), ForeColor=Color.White,
                    Font=new SysFont("맑은 고딕",8,FontStyle.Bold),
                    Alignment=DataGridViewContentAlignment.MiddleCenter }
            });

            dgv.CellClick      += Dgv_CellClick;
            dgv.CellEndEdit    += Dgv_CellEndEdit;
            dgv.CellFormatting += Dgv_CellFormatting;

            // 우클릭 메뉴
            var ctx = new ContextMenuStrip();
            ctx.Items.Add("전화번호 복사",     null, (s,e)=>CopyCol("ph"));
            ctx.Items.Add("주소 복사",         null, (s,e)=>CopyCol("addr"));
            ctx.Items.Add(new ToolStripSeparator());
            ctx.Items.Add("네이버 지도 검색",   null, (s,e)=>OpenNaverSearch());
            ctx.Items.Add("네이버 전화번호 검색",null, (s,e)=>OpenPhoneSearch());
            ctx.Items.Add(new ToolStripSeparator());
            ctx.Items.Add("선택 삭제",          null, (s,e)=>DeleteSelected());
            dgv.ContextMenuStrip = ctx;
        }

        private static DataGridViewTextBoxColumn Col(string hdr, string name, int w,
            bool ro=true, DataGridViewContentAlignment align=DataGridViewContentAlignment.MiddleLeft) =>
            new DataGridViewTextBoxColumn { HeaderText=hdr, Name=name, Width=w, ReadOnly=ro,
                DefaultCellStyle={Alignment=align} };

        private void RefreshGrid()
        {
            var list = GetFiltered();
            dgv.SuspendLayout();
            dgv.Rows.Clear();
            for(int i=0; i<list.Count; i++) {
                var e = list[i];
                int ri = dgv.Rows.Add();
                var row = dgv.Rows[ri];
                row.Tag = e;
                row.Cells["chk"].Value  = false;
                row.Cells["no"].Value   = i+1;
                row.Cells["at"].Value   = e.CollectedAt.Length>15 ? e.CollectedAt[..16] : e.CollectedAt;
                row.Cells["cat"].Value  = e.Category;
                row.Cells["dt"].Value   = e.DetailType;
                // 실제 정보 표시 (마스킹 아닌 실제값)
                row.Cells["nm"].Value   = e.RealName.Length > 0 ? e.RealName : e.NameMasked;
                row.Cells["ph"].Value   = e.RealPhone.Length > 0 ? e.RealPhone : e.PhoneMasked;
                row.Cells["addr"].Value = e.AddressMasked;
                row.Cells["placeurl"].Value = e.PlaceUrl.Length > 0 ? "🔗" : "";
                row.Cells["status"].Value = string.IsNullOrEmpty(e.CallStatus) ? "미연결" : e.CallStatus;
                row.Cells["memo"].Value   = e.Memo;
                row.Cells["save"].Value   = "저  장";
            }
            dgv.ResumeLayout();
            UpdateCounts();
        }

        private List<PlaceEntry> GetFiltered()
        {
            // 매칭 성공한 항목만 표시
            var q = _data.Where(x => x.MatchStatus == "성공").AsEnumerable();
            string kw = txtSearch?.Text.Trim()??"";
            if(!string.IsNullOrEmpty(kw))
                q = q.Where(x => x.RealName.Contains(kw)||
                                  x.RealPhone.Contains(kw)||
                                  x.DetailType.Contains(kw)||
                                  x.Category.Contains(kw));
            string cat = cmbCat?.SelectedItem?.ToString()??"";
            if(!string.IsNullOrEmpty(cat)&&cat!="전체")
                q = q.Where(x => x.Category.Contains(cat)||x.DetailType.Contains(cat));
            if(chkDate?.Checked==true) {
                var from = dtpFrom.Value.Date;
                var to   = dtpTo.Value.Date.AddDays(1);
                q = q.Where(x => {
                    if(DateTime.TryParse(x.CollectedAt, out var dt))
                        return dt>=from && dt<to;
                    return true;
                });
            }
            return q.ToList();
        }

        private void UpdateCounts()
        {
            int total = _data.Count(x => x.MatchStatus == "성공");
            int today = _data.Count(x => x.MatchStatus == "성공" &&
                x.CollectedAt.StartsWith(DateTime.Today.ToString("yyyy-MM-dd")));
            if(lblTotal!=null) lblTotal.Text = $"전체 {total:N0}건";
            if(lblToday!=null) lblToday.Text = $"금일 {today:N0}건";
        }

        private void SetStatus(string msg, Color col) {
            // 매칭 진행상황 헤더 표시 안 함 (내부 로그만)
            System.Diagnostics.Debug.WriteLine($"[Status] {msg}");
        }

        // ── 이벤트 ───────────────────────────────────────────────────
        private void Dgv_CellClick(object? s, DataGridViewCellEventArgs e)
        {
            if(e.RowIndex<0) return;
            var row   = dgv.Rows[e.RowIndex];
            var entry = row.Tag as PlaceEntry; if(entry==null) return;
            string col = dgv.Columns[e.ColumnIndex].Name;

            if(col=="placeurl" && !string.IsNullOrEmpty(entry.PlaceUrl))
                Open(entry.PlaceUrl);

            if(col=="status") {
                // 클릭마다 순환: 미연결→통화→관심→부재→블랙→미연결
                entry.CallStatus = entry.CallStatus switch {
                    "미연결" => "통화",
                    "통화"   => "관심",
                    "관심"   => "부재",
                    "부재"   => "블랙",
                    _        => "미연결"
                };
                row.Cells["status"].Value = entry.CallStatus;
                SaveLocalData();
                dgv.InvalidateRow(e.RowIndex);
            }

            if(col=="save") {
                entry.Memo = row.Cells["memo"].Value?.ToString()??"";
                SaveLocalData();
            }
        }

        private void Dgv_CellEndEdit(object? s, DataGridViewCellEventArgs e)
        {
            if(e.RowIndex<0) return;
            var entry = dgv.Rows[e.RowIndex].Tag as PlaceEntry; if(entry==null) return;
            string col = dgv.Columns[e.ColumnIndex].Name;
            if(col=="memo") entry.Memo = dgv.Rows[e.RowIndex].Cells["memo"].Value?.ToString()??"";
        }

        private void Dgv_CellFormatting(object? s, DataGridViewCellFormattingEventArgs e)
        {
            if(e.RowIndex<0) return;
            string col = dgv.Columns[e.ColumnIndex].Name;
            if(col=="status") {
                string val = e.Value?.ToString()??"미연결";
                (e.CellStyle.BackColor, e.CellStyle.ForeColor) = val switch {
                    "통화" => (Color.FromArgb(5,150,105),  Color.White),
                    "관심" => (Color.FromArgb(37,99,235),  Color.White),
                    "부재" => (Color.FromArgb(234,88,12),  Color.White),
                    "블랙" => (Color.FromArgb(220,38,38),  Color.White),
                    _      => (Color.FromArgb(148,163,184),Color.White)
                };
            }
            // 버튼 컬럼 배경 강제 통일 (교대색 무시)
            if(col=="placeurl") {
                e.CellStyle.BackColor = Color.FromArgb(5,150,105);
                e.CellStyle.ForeColor = Color.White;
            }
            if(col=="save") {
                e.CellStyle.BackColor = Color.FromArgb(37,99,235);
                e.CellStyle.ForeColor = Color.White;
            }
        }

        // ── 네이버 검색 ──────────────────────────────────────────────
        private void OpenNaverSearch(PlaceEntry? entry = null)
        {
            entry ??= dgv.CurrentRow?.Tag as PlaceEntry;
            if(entry==null) return;
            if(!string.IsNullOrEmpty(entry.PlaceUrl)) { Open(entry.PlaceUrl); return; }
            string addr = entry.AddressMasked.Replace("****","").Trim();
            string q    = Uri.EscapeDataString($"{addr} {entry.DetailType}");
            Open($"https://map.naver.com/p/search/{q}");
        }

        private void OpenPhoneSearch()
        {
            if(dgv.CurrentRow?.Tag is not PlaceEntry e) return;
            string ph = !string.IsNullOrEmpty(e.RealPhone) ? e.RealPhone :
                        Regex.Replace(e.PhoneMasked, @"\*", "");
            Open($"https://search.naver.com/search.naver?query={Uri.EscapeDataString(ph)}");
        }

        private static void Open(string url) {
            try { System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(url){UseShellExecute=true}); }
            catch{}
        }

        // ── 복사 ─────────────────────────────────────────────────────
        private void CopyCol(string col)
        {
            if(dgv.CurrentRow?.Tag is not PlaceEntry e) return;
            string val = col switch {
                "ph"   => e.RealPhone.Length > 0 ? e.RealPhone : e.PhoneMasked,
                "addr" => e.AddressMasked,
                _      => ""
            };
            if(!string.IsNullOrEmpty(val)) Clipboard.SetText(val);
        }

        // ── 삭제 ─────────────────────────────────────────────────────
        private void DeleteSelected()
        {
            var toRemove = dgv.Rows.Cast<DataGridViewRow>()
                .Where(r => r.Tag is PlaceEntry && r.Cells["chk"].Value is true)
                .Select(r => (PlaceEntry)r.Tag!).ToList();
            if(toRemove.Count==0) {
                MessageBox.Show("삭제할 항목을 체크해주세요.","알림",
                    MessageBoxButtons.OK, MessageBoxIcon.Information); return;
            }
            if(MessageBox.Show($"{toRemove.Count}개 항목을 삭제하시겠습니까?","확인",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question)!=DialogResult.Yes) return;
            foreach(var e in toRemove) { _data.Remove(e); _keys.Remove(e.UniqueKey); }
            SaveLocalData(); RefreshGrid();
        }

        private void DeleteAll()
        {
            if(MessageBox.Show("모든 데이터를 삭제하시겠습니까?\n되돌릴 수 없습니다.","전체 삭제",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning)!=DialogResult.Yes) return;
            _data.Clear(); _keys.Clear();
            SaveLocalData(); RefreshGrid();
        }

        // ── 엑셀(CSV) 내보내기 ────────────────────────────────────────
        private void ExportExcel()
        {
            var list = GetFiltered();
            if(list.Count==0){ MessageBox.Show("내보낼 데이터가 없습니다."); return; }
            using var dlg = new SaveFileDialog {
                Filter="CSV 파일 (*.csv)|*.csv|모든 파일|*.*",
                FileName=$"플레이스DB_{DateTime.Now:yyyyMMdd_HHmmss}.csv",
                DefaultExt="csv"
            };
            if(dlg.ShowDialog()!=DialogResult.OK) return;
            var sb = new StringBuilder();
            sb.AppendLine("수집일시,분류,상세업종,상호명,전화번호,주소,플레이스URL,상태,메모");
            foreach(var e in list)
                sb.AppendLine($"\"{e.CollectedAt}\",\"{e.Category}\",\"{e.DetailType}\"," +
                              $"\"{e.RealName}\",\"{e.RealPhone}\",\"{e.AddressMasked}\"," +
                              $"\"{e.PlaceUrl}\",\"{e.CallStatus}\",\"{e.Memo}\"");
            File.WriteAllText(dlg.FileName, sb.ToString(), Encoding.UTF8);
            MessageBox.Show($"{list.Count}건 저장!\n{dlg.FileName}","내보내기 완료");
        }

        // ════════════════════════════════════════════════════════════════
        //  UI 빌드
        // ════════════════════════════════════════════════════════════════
        private void BuildUI()
        {
            Text = "N사 플레이스 신규등록 DB 수집기";
            Icon = SystemIcons.Application;
            Size = new Size(1480, 900);
            MinimumSize = new Size(1200, 700);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = C_BG;
            Font = new SysFont("맑은 고딕", 9);

            tray = new NotifyIcon { Icon=SystemIcons.Application,
                Text="플레이스 DB 수집기", Visible=true };
            var tm = new ContextMenuStrip();
            tm.Items.Add("열기",null,(s,e)=>{Show();WindowState=FormWindowState.Normal;BringToFront();});
            tm.Items.Add("즉시 수집",null,async(s,e)=>await CollectAsync());
            tm.Items.Add("종료",null,(s,e)=>{tray.Visible=false;Application.Exit();});
            tray.ContextMenuStrip = tm;
            tray.DoubleClick += (s,e)=>{Show();WindowState=FormWindowState.Normal;BringToFront();};

            BuildHeader();
            BuildPanels();
            Controls.AddRange(new Control[]{pnlHdr, pnlBody});
        }

        private void BuildHeader()
        {
            pnlHdr = new Panel { Height=64, BackColor=C_HDR, Dock=DockStyle.Top };
            pnlHdr.Controls.Add(new Label {
                Text="N사 플레이스 신규등록 DB 수집기",
                Font=new SysFont("맑은 고딕",14,FontStyle.Bold), ForeColor=Color.White,
                Location=new Point(20,20), AutoSize=true
            });

            lblStatus = new Label { Visible=false, AutoSize=true };

            // 우측 사용자
            string lic = _isLifetime?"평생":(_endAt.Length>9?_endAt[..10]+"까지":_licType);
            var pnlUser = new Panel { Height=60, Width=340, BackColor=Color.Transparent };
            pnlUser.Controls.Add(new Label {
                Text=$"  {_nick}님", Font=new SysFont("맑은 고딕",10,FontStyle.Bold),
                ForeColor=Color.White, Location=new Point(0,8), AutoSize=true
            });
            pnlUser.Controls.Add(new Label {
                Text=$"  {lic}  ", Font=new SysFont("맑은 고딕",8,FontStyle.Bold),
                ForeColor=Color.White, BackColor=C_GRN, Location=new Point(0,32),
                AutoSize=true, Padding=new Padding(4,2,4,2)
            });
            pnlHdr.Controls.Add(pnlUser);
            pnlHdr.Resize += (s,e)=>pnlUser.Location=new Point(pnlHdr.Width-345,0);
        }

        private void BuildPanels()
        {
            // 사이드바/탭 제거 - 실시간 DB만
            pnlSide = new Panel { Width=0, BackColor=C_DARK };
            navBtns = new Button[0];

            pnlBody = new Panel { BackColor=C_BG };
            BuildLivePanel();
            pnlStat = new Panel { Visible=false };
            pnlCfg  = new Panel { Visible=false };
            pnlBody.Controls.Add(pnlLive);
        }

        private void BuildLivePanel()
        {
            pnlLive = new Panel { BackColor=C_BG };

            // ── 툴바 (다크 테마) ─────────────────────────────────────
            var tb = new Panel { Height=58, BackColor=C_HDR2, Dock=DockStyle.Top };
            tb.Controls.Add(new Panel{
                Location=new Point(0,57), Size=new Size(4000,1),
                BackColor=Color.FromArgb(55,65,81)
            });

            int x=14;

            // 검색 박스
            txtSearch = new TextBox {
                Location=new Point(x,14), Size=new Size(180,30),
                Font=new SysFont("맑은 고딕",10),
                BorderStyle=BorderStyle.FixedSingle,
                BackColor=Color.FromArgb(55,65,81),
                ForeColor=Color.White
            };
            txtSearch.TextChanged += (s,e)=>RefreshGrid();
            tb.Controls.Add(new Label {
                Text="🔍", Location=new Point(x,17),
                ForeColor=Color.FromArgb(148,163,184),
                Font=new SysFont("맑은 고딕",10), AutoSize=true
            });
            txtSearch.Location = new Point(x+22,15);
            txtSearch.Size = new Size(160,28);
            tb.Controls.Add(txtSearch); x+=190;

            // 분류
            cmbCat = new ComboBox {
                Location=new Point(x,15), Size=new Size(120,28),
                Font=new SysFont("맑은 고딕",9),
                DropDownStyle=ComboBoxStyle.DropDownList,
                BackColor=Color.FromArgb(55,65,81),
                ForeColor=Color.White, FlatStyle=FlatStyle.Flat
            };
            cmbCat.Items.AddRange(new object[]{"전체","음식점","쇼핑·유통","서비스·산업","교육·학문","숙박","의료","기타"});
            cmbCat.SelectedIndex=0;
            cmbCat.SelectedIndexChanged += (s,e)=>RefreshGrid();
            tb.Controls.Add(cmbCat); x+=130;

            // 날짜 필터
            chkDate = new CheckBox {
                Text="날짜", Location=new Point(x,19),
                Font=new SysFont("맑은 고딕",9),
                ForeColor=Color.FromArgb(148,163,184), AutoSize=true
            };
            chkDate.CheckedChanged += (s,e)=>RefreshGrid();
            tb.Controls.Add(chkDate); x+=52;

            dtpFrom = new DateTimePicker {
                Location=new Point(x,15), Size=new Size(108,28),
                Format=DateTimePickerFormat.Short, Value=DateTime.Today,
                CalendarForeColor=C_TXT
            };
            dtpFrom.ValueChanged += (s,e)=>{ if(chkDate.Checked) RefreshGrid(); };
            tb.Controls.Add(dtpFrom); x+=116;

            tb.Controls.Add(new Label {
                Text="~", Location=new Point(x,19),
                ForeColor=Color.FromArgb(148,163,184),
                Font=new SysFont("맑은 고딕",10), AutoSize=true
            }); x+=18;

            dtpTo = new DateTimePicker {
                Location=new Point(x,15), Size=new Size(108,28),
                Format=DateTimePickerFormat.Short, Value=DateTime.Today
            };
            dtpTo.ValueChanged += (s,e)=>{ if(chkDate.Checked) RefreshGrid(); };
            tb.Controls.Add(dtpTo); x+=120;

            // 버튼들 (우측 정렬용 별도 패널)
            var btnPnl = new Panel { BackColor=Color.Transparent, Height=58 };
            int bx = 8;
            btnPnl.Controls.Add(TBtn("즉시수집", C_ACC, new Point(bx,10), async(s,e)=>await CollectAsync())); bx+=110;
            btnPnl.Controls.Add(TBtn("엑셀저장", C_GRN, new Point(bx,10), (s,e)=>ExportExcel())); bx+=110;
            btnPnl.Controls.Add(TBtn("선택삭제", C_ORG, new Point(bx,10), (s,e)=>DeleteSelected())); bx+=110;
            btnPnl.Controls.Add(TBtn("전체삭제", C_RED, new Point(bx,10), (s,e)=>DeleteAll())); bx+=110;
            btnPnl.Width = bx+4;
            tb.Controls.Add(btnPnl);
            tb.Resize += (s,e)=>btnPnl.Location=new Point(tb.Width-btnPnl.Width-8,0);

            // ── 상태바 (하단) ────────────────────────────────────────
            var sb2 = new Panel { Height=32, BackColor=C_HDR2, Dock=DockStyle.Bottom };
            sb2.Controls.Add(new Panel{
                Location=new Point(0,0), Size=new Size(4000,1),
                BackColor=Color.FromArgb(55,65,81)
            });

            // 상태 항목들
            lblTotal    = SL("전체 0건",    new Point(16,8),  C_ACC);   sb2.Controls.Add(lblTotal);
            lblToday    = SL("금일 0건",    new Point(130,8), C_GRN);   sb2.Controls.Add(lblToday);
            lblLastPoll = SL("마지막 수집: -", new Point(244,8), Color.FromArgb(148,163,184)); sb2.Controls.Add(lblLastPoll);
            lblNextPoll = SL("다음 수집: -",   new Point(420,8), Color.FromArgb(148,163,184)); sb2.Controls.Add(lblNextPoll);

            // 우측 수집 중 표시
            var lblLive = new Label {
                Text="● LIVE", Font=new SysFont("맑은 고딕",8,FontStyle.Bold),
                ForeColor=C_GRN, AutoSize=true
            };
            sb2.Controls.Add(lblLive);
            sb2.Resize += (s,e)=>lblLive.Location=new Point(sb2.Width-70,9);

            BuildGrid();

            pnlLive.Controls.Add(dgv);
            pnlLive.Controls.Add(sb2);
            pnlLive.Controls.Add(tb);
        }

        // 상태바 라벨 헬퍼
        private static Label SL(string text, Point loc, Color col) =>
            new Label { Text=text, Font=new SysFont("맑은 고딕",9,FontStyle.Bold),
                ForeColor=col, Location=loc, AutoSize=true };

        // 툴바 버튼 헬퍼 (둥근 모서리 스타일)
        private static Button TBtn(string text, Color bg, Point loc, EventHandler handler) {
            var b = new Button {
                Text=text, Location=loc, Size=new Size(100,38),
                Font=new SysFont("맑은 고딕",9,FontStyle.Bold),
                ForeColor=Color.White, BackColor=bg,
                FlatStyle=FlatStyle.Flat, Cursor=Cursors.Hand
            };
            b.FlatAppearance.BorderSize=0;
            b.FlatAppearance.MouseOverBackColor=ControlPaint.Light(bg, 0.15f);
            b.Click+=handler;
            return b;
        }

        private void BuildStatPanel()
        {
            pnlStat = new Panel { BackColor=C_BG, Visible=false };
            pnlStat.Controls.Add(new Label {
                Text="📊 통계", Font=new SysFont("맑은 고딕",14,FontStyle.Bold),
                ForeColor=C_TXT, Location=new Point(20,20), AutoSize=true
            });

            var cards = new(string title, Color col, Func<string> val)[] {
                ("전체 수집건수", C_ACC, ()=>_data.Count.ToString("N0")+"건"),
                ("금일 수집건수", C_GRN, ()=>_data.Count(x=>
                    x.CollectedAt.StartsWith(DateTime.Today.ToString("yyyy-MM-dd"))).ToString("N0")+"건"),
                ("통화 완료",     C_GRN, ()=>_data.Count(x=>x.CallStatus=="통화").ToString("N0")+"건"),
                ("관심 업체",     C_ACC, ()=>_data.Count(x=>x.CallStatus=="관심").ToString("N0")+"건"),
                ("부재/블랙",     C_RED, ()=>_data.Count(x=>
                    x.CallStatus=="부재"||x.CallStatus=="블랙").ToString("N0")+"건"),
            };
            for(int i=0;i<cards.Length;i++) {
                int ci=i; var c=cards[i];
                var card = new Panel { Location=new Point(20+ci*175,65),
                    Size=new Size(165,90), BackColor=C_BG2, BorderStyle=BorderStyle.FixedSingle };
                card.Controls.Add(new Label { Text=c.title,
                    Font=new SysFont("맑은 고딕",9), ForeColor=C_DIM,
                    Location=new Point(10,10), AutoSize=true });
                var vl = new Label { Font=new SysFont("맑은 고딕",17,FontStyle.Bold),
                    ForeColor=c.col, Location=new Point(10,34), AutoSize=true };
                card.Controls.Add(vl);
                pnlStat.Controls.Add(card);
                pnlStat.VisibleChanged += (s,e)=>{ if(pnlStat.Visible) vl.Text=c.val(); };
            }
        }

        private void BuildCfgPanel()
        {
            pnlCfg = new Panel { BackColor=C_BG, Visible=false };
            var box = new Panel { Location=new Point(20,20), Size=new Size(500,360),
                BackColor=C_BG2, BorderStyle=BorderStyle.FixedSingle };

            box.Controls.Add(new Label { Text="⚙  설정",
                Font=new SysFont("맑은 고딕",12,FontStyle.Bold),
                ForeColor=C_TXT, Location=new Point(16,16), AutoSize=true });
            box.Controls.Add(new Panel { Location=new Point(0,46),
                Size=new Size(500,1), BackColor=C_BRD });

            box.Controls.Add(L2("수집 주기 (초)  [최소 30초]", new Point(16,62)));
            nudInterval = new NumericUpDown { Location=new Point(16,82), Size=new Size(120,28),
                Font=new SysFont("맑은 고딕",9), Minimum=30, Maximum=600, Value=_pollSec };
            box.Controls.Add(nudInterval);

            box.Controls.Add(L2("수집 대상 URL (변경 불필요)", new Point(16,126)));
            box.Controls.Add(new TextBox {
                Location=new Point(16,146), Size=new Size(468,28),
                Font=new SysFont("맑은 고딕",9), ReadOnly=true,
                Text=TARGET_URL, BackColor=C_BG3
            });

            box.Controls.Add(L2($"최대 보관: {MAX_ROWS}건  (초과 시 오래된 {AUTO_DEL}건 자동 삭제)",
                new Point(16,190)));
            box.Controls.Add(L2("데이터 저장 위치:", new Point(16,220)));
            box.Controls.Add(new TextBox {
                Location=new Point(16,240), Size=new Size(468,28),
                Font=new SysFont("맑은 고딕",9), ReadOnly=true,
                Text=DataPath, BackColor=C_BG3
            });

            lblCfgMsg = new Label { Location=new Point(16,285), Size=new Size(468,22),
                Font=new SysFont("맑은 고딕",9), ForeColor=C_GRN };
            box.Controls.Add(lblCfgMsg);

            box.Controls.Add(Btn("설정 저장", C_ACC, new Point(16,310), (s,e)=>{
                _pollSec = (int)nudInterval.Value;
                _timer?.Stop(); _timer?.Dispose();
                _countdownTimer?.Stop(); _countdownTimer?.Dispose();
                SaveCfg();
                StartTimer();
                lblCfgMsg.Text = $"저장 완료! ({_pollSec}초 주기로 재시작)";
            }));

            pnlCfg.Controls.Add(box);
        }

        private void SwitchTab(int idx)
        {
            _curTab=idx;
            pnlLive.Visible=idx==0; pnlStat.Visible=idx==1; pnlCfg.Visible=idx==2;
            for(int i=0;i<navBtns.Length;i++) {
                navBtns[i].BackColor = i==idx ? C_ACC : Color.Transparent;
                navBtns[i].ForeColor = i==idx ? Color.White : Color.FromArgb(148,163,184);
            }
        }

        private void DoLayout()
        {
            int h = ClientSize.Height - pnlHdr.Height;
            int w = ClientSize.Width;
            pnlHdr.Width  = ClientSize.Width;
            pnlSide.Location = new Point(0, pnlHdr.Height);
            pnlSide.Size     = new Size(0, h);
            pnlBody.Location = new Point(0, pnlHdr.Height);
            pnlBody.Size     = new Size(w, h);
            pnlLive.Size = new Size(w, h);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            foreach(DataGridViewRow row in dgv.Rows) {
                if(row.Tag is PlaceEntry en)
                    en.Memo = row.Cells["memo"].Value?.ToString()??"";
            }
            SaveLocalData(); SaveCfg();
            _timer?.Stop(); _timer?.Dispose();
            _countdownTimer?.Stop(); _countdownTimer?.Dispose();
            _matcher?.Dispose();
            tray.Visible=false;
            base.OnFormClosing(e);
        }

        // ── 헬퍼 ─────────────────────────────────────────────────────
        private static Label L2(string text, Point loc) =>
            new Label { Text=text, Font=new SysFont("맑은 고딕",9),
                ForeColor=Color.FromArgb(71,85,105), Location=loc, AutoSize=true };

        private static Button Btn(string text, Color bg, Point loc, EventHandler handler) {
            var b = new Button { Text=text, Location=loc, Size=new Size(96,30),
                Font=new SysFont("맑은 고딕",8,FontStyle.Bold), ForeColor=Color.White,
                BackColor=bg, FlatStyle=FlatStyle.Flat, Cursor=Cursors.Hand,
                TextAlign=ContentAlignment.MiddleCenter };
            b.FlatAppearance.BorderSize=0;
            b.FlatAppearance.MouseOverBackColor = ControlPaint.Light(bg, 0.2f);
            b.Click+=handler; return b;
        }
    }
}