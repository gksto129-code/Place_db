#nullable enable
using System;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Forms;
using System.Diagnostics;
using SysFont = System.Drawing.Font;

namespace PlaceDB
{
    public partial class Form1_PlaceDB : Form
    {
        private Form2_PlaceDB? _main;
        private const string PRODUCT_CODE = "place_db";
        private const string API_BASE     = "https://xn--hz2b95sijau72a94ermd.com";

        private static readonly Color C_BG   = Color.FromArgb(248, 249, 252);
        private static readonly Color C_ACC  = Color.FromArgb(37,  99,  235);
        private static readonly Color C_TXT  = Color.FromArgb(15,  23,  42);
        private static readonly Color C_DIM  = Color.FromArgb(100, 116, 139);
        private static readonly Color C_RED  = Color.FromArgb(220, 38,  38);
        private static readonly Color C_DARK = Color.FromArgb(10,  14,  26);

        private TextBox txtId = null!, txtPw = null!;
        private Button  btnLogin = null!, btnReg = null!;
        private Label   lblMsg = null!;

        public Form1_PlaceDB()
        {
            InitializeComponent();
            Build();
        }
        private void Form1_Load(object sender, EventArgs e) { }

        private void Build()
        {
            Text = "N사 플레이스 신규등록 DB 수집기 — 로그인";
            Size = MinimumSize = MaximumSize = new Size(880, 580);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = C_BG;

            // ── 왼쪽 다크 패널 ──────────────────────────────────────────
            var pL = new Panel { Location=new Point(0,0), Size=new Size(420,580), BackColor=C_DARK };

            pL.Controls.Add(new Label {
                Text = "N사 플레이스\n신규등록 DB 수집기",
                Font = new SysFont("맑은 고딕",18,FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(30,200), Size = new Size(360,90),
                TextAlign = ContentAlignment.MiddleCenter
            });
            pL.Controls.Add(new Label {
                Text = "실시간 신규 업체 DB 자동 수집 솔루션\n각 PC에서 직접 수집 · 로컬 저장 · 즉시 확인",
                Font = new SysFont("맑은 고딕",9), ForeColor = Color.FromArgb(148,163,184),
                Location = new Point(30,300), Size = new Size(360,50),
                TextAlign = ContentAlignment.MiddleCenter
            });
            pL.Controls.Add(new Label {
                Text = "© F&Marketing  v1.0",
                Font = new SysFont("맑은 고딕",8), ForeColor = Color.FromArgb(71,85,105),
                Location = new Point(30,550), Size = new Size(360,20),
                TextAlign = ContentAlignment.MiddleCenter
            });

            // ── 오른쪽 로그인 ──────────────────────────────────────────
            var pR = new Panel { Location=new Point(420,0), Size=new Size(460,580), BackColor=C_BG };

            pR.Controls.Add(new Label {
                Text = "로그인", Font=new SysFont("맑은 고딕",22,FontStyle.Bold),
                ForeColor=C_TXT, Location=new Point(50,90), Size=new Size(360,45)
            });
            pR.Controls.Add(new Label {
                Text = "계정을 입력하여 서비스를 이용하세요",
                Font=new SysFont("맑은 고딕",10), ForeColor=C_DIM,
                Location=new Point(50,140), Size=new Size(360,25)
            });

            pR.Controls.Add(new Label { Text="아이디", Font=new SysFont("맑은 고딕",9,FontStyle.Bold),
                ForeColor=C_TXT, Location=new Point(50,200), AutoSize=true });
            txtId = MakeTxt(new Point(50,222), 360);
            pR.Controls.Add(txtId);

            pR.Controls.Add(new Label { Text="비밀번호", Font=new SysFont("맑은 고딕",9,FontStyle.Bold),
                ForeColor=C_TXT, Location=new Point(50,276), AutoSize=true });
            txtPw = MakeTxt(new Point(50,298), 360, pw:true);
            pR.Controls.Add(txtPw);

            btnLogin = new Button {
                Text="로그인", Location=new Point(50,360), Size=new Size(360,48),
                Font=new SysFont("맑은 고딕",13,FontStyle.Bold),
                ForeColor=Color.White, BackColor=C_ACC,
                FlatStyle=FlatStyle.Flat, Cursor=Cursors.Hand
            };
            btnLogin.FlatAppearance.BorderSize = 0;
            btnLogin.Click += BtnLogin_Click;
            pR.Controls.Add(btnLogin);

            lblMsg = new Label {
                Font=new SysFont("맑은 고딕",9), ForeColor=C_RED,
                Location=new Point(50,418), Size=new Size(360,24),
                TextAlign=ContentAlignment.MiddleCenter
            };
            pR.Controls.Add(lblMsg);

            btnReg = new Button {
                Text="회원가입", Location=new Point(50,452), Size=new Size(360,36),
                Font=new SysFont("맑은 고딕",10), ForeColor=C_ACC,
                BackColor=Color.Transparent, FlatStyle=FlatStyle.Flat, Cursor=Cursors.Hand
            };
            btnReg.FlatAppearance.BorderSize = 0;
            btnReg.Click += (s,e) => {
                try { Process.Start(new ProcessStartInfo($"{API_BASE}/bbs/register.php"){ UseShellExecute=true }); }
                catch { MessageBox.Show("사이트를 열 수 없습니다."); }
            };
            pR.Controls.Add(btnReg);

            Controls.AddRange(new Control[]{ pL, pR });

            txtId.KeyDown += (s,e) => { if(e.KeyCode==Keys.Enter) txtPw.Focus(); };
            txtPw.KeyDown += (s,e) => { if(e.KeyCode==Keys.Enter) BtnLogin_Click(s,e); };
            ActiveControl = txtId;
        }

        private async void BtnLogin_Click(object? s, EventArgs e)
        {
            string id = txtId.Text.Trim(), pw = txtPw.Text;
            if(string.IsNullOrEmpty(id)||string.IsNullOrEmpty(pw)) {
                lblMsg.ForeColor=C_RED; lblMsg.Text="아이디와 비밀번호를 입력하세요."; return;
            }
            btnLogin.Enabled=false; btnLogin.Text="로그인 중…"; lblMsg.Text="";
            try {
                using var http = new HttpClient{ Timeout=TimeSpan.FromSeconds(15) };
                var body = new FormUrlEncodedContent(new[] {
                    new KeyValuePair<string,string>("mb_id",id),
                    new KeyValuePair<string,string>("mb_password",pw),
                    new KeyValuePair<string,string>("product_code",PRODUCT_CODE)
                });
                var resp = await http.PostAsync($"{API_BASE}/bbs/api_login_program.php", body);
                var json = await resp.Content.ReadAsStringAsync();
                var doc  = JsonDocument.Parse(json);
                var root = doc.RootElement;
                var data = root.TryGetProperty("data", out var d) ? d : root;

                bool loginOk = data.TryGetProperty("login_ok",out var lo) && lo.GetBoolean();
                bool canUse  = data.TryGetProperty("can_use", out var cu) && cu.GetBoolean();
                string reason= data.TryGetProperty("reason",  out var r)  ? r.GetString()??"" : "";

                if(!loginOk) {
                    lblMsg.ForeColor=C_RED;
                    lblMsg.Text = reason switch {
                        "not_found"      => "존재하지 않는 아이디입니다.",
                        "wrong_password" => "비밀번호가 일치하지 않습니다.",
                        "blocked"        => "차단 또는 탈퇴된 회원입니다.",
                        _                => "로그인에 실패했습니다."
                    };
                    return;
                }
                if(!canUse) {
                    string msg = reason switch {
                        "no_license" => "사용 권한이 없습니다. 구매 후 이용해주세요.",
                        "expired"    => "구독이 만료되었습니다. 갱신 후 이용해주세요.",
                        _            => "사용 권한이 없습니다."
                    };
                    if(MessageBox.Show(msg+"\n\n결제 페이지로 이동하시겠습니까?",
                        "권한 없음", MessageBoxButtons.YesNo, MessageBoxIcon.Information)==DialogResult.Yes)
                        Process.Start(new ProcessStartInfo(
                            $"{API_BASE}/purchase.php?product={PRODUCT_CODE}"){UseShellExecute=true});
                    return;
                }

                string nick    = data.TryGetProperty("mb_nick",     out var nn) ? nn.GetString()??"" : id;
                string licType = data.TryGetProperty("license_type",out var lt) ? lt.GetString()??"" : "";
                string endAt   = data.TryGetProperty("end_at",out var ea) && ea.ValueKind!=JsonValueKind.Null
                                 ? ea.GetString()??"" : "";
                bool isLife    = data.TryGetProperty("is_lifetime", out var il) && il.GetBoolean();

                if(_main==null||_main.IsDisposed) {
                    _main = new Form2_PlaceDB(id, nick, licType, isLife, endAt);
                    _main.FormClosed += (ss,ee) => {
                        try { _main?.Dispose(); _main=null; } catch{}
                        try { if(!IsDisposed) Close(); } catch{}
                        Environment.Exit(0);
                    };
                }
                _main.Show(); _main.BringToFront(); Hide();
            }
            catch(Exception ex) {
                lblMsg.ForeColor=C_RED; lblMsg.Text="서버 연결 실패: "+ex.Message;
            }
            finally {
                if(!IsDisposed){ btnLogin.Enabled=true; btnLogin.Text="로그인"; }
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            try { Application.ExitThread(); } catch{}
        }

        private static TextBox MakeTxt(Point loc, int w, bool pw=false) =>
            new TextBox {
                Location=loc, Size=new Size(w,38),
                Font=new SysFont("맑은 고딕",11),
                BorderStyle=BorderStyle.FixedSingle, BackColor=Color.White,
                ForeColor=Color.FromArgb(15,23,42), UseSystemPasswordChar=pw
            };

        private void button1_Click(object sender, EventArgs e) => BtnLogin_Click(sender,e);
        private void button2_Click(object sender, EventArgs e) {}
        private void textBox1_TextChanged(object sender, EventArgs e) {}
        private void textBox2_TextChanged(object sender, EventArgs e) {}
    }
}