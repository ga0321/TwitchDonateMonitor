using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Policy;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DonateMonitor
{
    public partial class Startup : Form
    {
        public Startup()
        {
            InitializeComponent();

            Tb_ECPayAPIURL.Text = Setting.Read(Setting.kECPAY_APIURL);
            Tb_OPayAPIURL.Text = Setting.Read(Setting.kOPAY_APIURL);
            Tb_StreamlabsKey.Text = Setting.Read(Setting.kSTREAMLABS_KEY);
            Tb_HiveBeeAPIURL.Text = Setting.Read(Setting.kHIVEBEE_KEY);
            Tb_SoundAlertsURL.Text = Setting.Read(Setting.kSOUNDALERTS_OVERLAY_URL);
            //Tb_StreamBoostMaxTextURL.Text = Setting.Read(Setting.kSTREAMBOOSTMAX_TEXT_OVERLAY_URL);
            //Tb_StreamBoostMaxVideoURL.Text = Setting.Read(Setting.kSTREAMBOOSTMAX_VIDEO_OVERLAY_URL);

            // 檢查是否有舊紀錄
            try
            {
                if (Global.EnableStartupCheckOldData && DonateDB.HasAnyRecord())
                {
                    var result = MessageBox.Show(
                        "發現上次的舊紀錄，是否要清除？",
                        "DonateMonitor",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question);

                    if (result == DialogResult.Yes)
                    {
                        string exportedFile = DonateDB.ExportToCsv();
                        if (!string.IsNullOrEmpty(exportedFile))
                            MessageBox.Show($"已匯出備份檔案: {exportedFile}", "DonateMonitor", MessageBoxButtons.OK, MessageBoxIcon.Information);

                        DonateDB.ClearAll();
                    }
                }
            }
            catch (Exception ex)
            {
                Global.WriteErrorLog($"[Startup] 檢查舊紀錄失敗: {ex}");
            }
        }

        private static bool GetHttpResponse(string sApiUrl, out string osResult)
        {
            osResult = null;

            // 確保 TLS 1.2（非常重要）
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;

            using (var client = new HttpClient())
            {
                client.Timeout = System.Threading.Timeout.InfiniteTimeSpan;
                client.DefaultRequestHeaders.Add(
                    "User-Agent",
                    "DonateMonitor/v1.0"
                );

                var response = client.GetAsync(sApiUrl).Result;
                if (response.IsSuccessStatusCode)
                {
                    osResult = response.Content.ReadAsStringAsync().Result;
                    return true;
                }
            }

            return false;
        }

        #region ECPAY
        private static string GetECPayLoginToken(string text)
        {
            var match = Regex.Match(
                text,
                // 新版頁面：alertBoxToken = { value: "..." }；舊版頁面：this.loginToken = "..."
                @"(?:alertBoxToken\s*=\s*\{\s*value\s*:|this\.loginToken\s*=)\s*""([^""]+)"""
            );

            return match.Success ? match.Groups[1].Value : null;
        }
        private static bool InitECPay(string sApiUrl)
        {
            try
            {
                if (!GetHttpResponse(sApiUrl, out string sResult) && string.IsNullOrEmpty(sResult))
                {
                    Global.ShowError("綠界初始化失敗，請稍後再試");
                    return false;
                }
#if DEBUG
                Console.WriteLine(sResult);
#endif
                Global.ECPAY_LoginToken = GetECPayLoginToken(sResult);
                ServiceListener.ECPay.MarkTokenFetched();
                if (string.IsNullOrEmpty(Global.ECPAY_LoginToken))
                {
                    Global.ShowError("綠界初始化失敗，可能API參數已變更，請聯絡作者");
                    return false;
                }

                var apiUri = new Uri(sApiUrl);
                Global.ECPAY_ListenKey = apiUri.Segments.Last();
                Global.ECPAY_TokenURL = new Uri(apiUri, $"/Broadcaster/AlertBoxToken/{Global.ECPAY_ListenKey}").AbsoluteUri;

#if DEBUG
                Console.WriteLine($"sECPAY_LoginToken: {Global.ECPAY_LoginToken}");
                Console.WriteLine($"sECPAY_ListenKey: {Global.ECPAY_ListenKey}");
#endif
                return true;
            }
            catch (Exception e)
            {
                Global.ShowError($"綠界初始化失敗: {e.Message}", true);
            }
            return false;
        }
        #endregion

        #region OPAY
        private static bool InitOPay(string sApiUrl)
        {
            try
            {
                if (!GetHttpResponse(sApiUrl, out string sResult) && string.IsNullOrEmpty(sResult))
                {
                    Global.ShowError("歐富寶初始化失敗，請稍後再試");
                    return false;
                }
#if DEBUG
                Console.WriteLine(sResult);
#endif

                Global.OPAY_ListenKey = new Uri(sApiUrl).Segments.Last();

#if DEBUG
                Console.WriteLine($"sOPAY_ListenKey: {Global.OPAY_ListenKey}");
#endif
                return true;
            }
            catch (Exception e)
            {
                Global.ShowError($"歐富寶初始化失敗: {e.Message}", true);
            }
            return false;
        }
        #endregion

        #region HiveBee
        private static bool InitHiveBee(string sApiUrl)
        {
            try
            {
                if (!GetHttpResponse(sApiUrl, out string sResult) && string.IsNullOrEmpty(sResult))
                {
                    Global.ShowError("HiveBee初始化失敗，請稍後再試");
                    return false;
                }
#if DEBUG
                Console.WriteLine(sResult);
#endif

                Global.HiveBeeKey = new Uri(sApiUrl).Segments.Last();

#if DEBUG
                Console.WriteLine($"HiveBeeKey: {Global.HiveBeeKey}");
#endif
                return true;
            }
            catch (Exception e)
            {
                Global.ShowError($"HiveBee初始化失敗: {e.Message}", true);
            }
            return false;
        }
        #endregion

        #region SoundAlerts
        private bool InitSoundAlerts(string sUrl)
        {
            Setting.Save(Setting.kSOUNDALERTS_OVERLAY_URL, sUrl);
            Global.SoundAlertsOverlayUrl = sUrl;
            return true;
        }
        #endregion

        #region StreamBoostMax_Text
        private bool InitStreamBoostMax_Text(string sUrl)
        {
            Setting.Save(Setting.kSTREAMBOOSTMAX_TEXT_OVERLAY_URL, sUrl);
            Global.StreamBoostMax_Text_OverlayUrl = sUrl;
            return true;
        }
        #endregion

        #region StreamBoostMax_Video
        private bool InitStreamBoostMax_Video(string sUrl)
        {
            Setting.Save(Setting.kSTREAMBOOSTMAX_VIDEO_OVERLAY_URL, sUrl);
            Global.StreamBoostMax_Video_OverlayUrl = sUrl;
            return true;
        }
        #endregion

        #region StreamLabs
        private bool InitStreamLabs(string sApiUrl)
        {
            var tb = Tb_StreamlabsKey;
            Setting.Save(Setting.kSTREAMLABS_KEY, tb.Text);
            Global.StreamlabsKey = tb.Text;
            return true;
        }
        #endregion

        private void BtInitECPay_Click()
        {
            var tb = Tb_ECPayAPIURL;
            string sApiUrl = tb.Text;
            if (string.IsNullOrEmpty(sApiUrl))
            {
                // 清空輸入時，一併清除已保存的設定
                Setting.Save(Setting.kECPAY_APIURL, "");
                Global.ECPAY_ListenKey = "";
                return;
            }

            Setting.Save(Setting.kECPAY_APIURL, sApiUrl);
            if (InitECPay(sApiUrl))
            {
                tb.Enabled = false;
            }
        }

        private void BtInitOPay_Click()
        {
            var tb = Tb_OPayAPIURL;
            string sApiUrl = tb.Text;
            if (string.IsNullOrEmpty(sApiUrl))
            {
                // 清空輸入時，一併清除已保存的設定
                Setting.Save(Setting.kOPAY_APIURL, "");
                Global.OPAY_ListenKey = "";
                return;
            }

            Setting.Save(Setting.kOPAY_APIURL, sApiUrl);
            if (InitOPay(sApiUrl))
            {
                tb.Enabled = false;
            }
        }

        private void BtInitStreamLabs_Click()
        {
            var tb = Tb_StreamlabsKey;
            string sApiUrl = tb.Text;
            if (string.IsNullOrEmpty(sApiUrl))
            {
                // 清空輸入時，一併清除已保存的設定
                Setting.Save(Setting.kSTREAMLABS_KEY, "");
                Global.StreamlabsKey = "";
                return;
            }

            if (InitStreamLabs(sApiUrl))
            {
                tb.Enabled = false;
            }
        }

        private void BtInitHiveBee_Click()
        {
            var tb = Tb_HiveBeeAPIURL;
            string sApiUrl = tb.Text;
            if (string.IsNullOrEmpty(sApiUrl))
            {
                // 清空輸入時，一併清除已保存的設定
                Setting.Save(Setting.kHIVEBEE_KEY, "");
                Global.HiveBeeKey = "";
                return;
            }

            Setting.Save(Setting.kHIVEBEE_KEY, sApiUrl);
            if (InitHiveBee(sApiUrl))
            {
                tb.Enabled = false;
            }
        }

        private void BtInitSoundAlerts_Click()
        {
            var tb = Tb_SoundAlertsURL;
            string sUrl = tb.Text;
            if (string.IsNullOrEmpty(sUrl))
            {
                // 清空輸入時，一併清除已保存的設定
                Setting.Save(Setting.kSOUNDALERTS_OVERLAY_URL, "");
                Global.SoundAlertsOverlayUrl = "";
                return;
            }

            if (InitSoundAlerts(sUrl))
            {
                tb.Enabled = false;
            }
        }

        /*private void BtInitStreamBoostMax_Text_Click()
        {
            var tb = Tb_StreamBoostMaxTextURL;
            string sUrl = tb.Text;
            if (string.IsNullOrEmpty(sUrl))
            {
                // 清空輸入時，一併清除已保存的設定
                Setting.Save(Setting.kSTREAMBOOSTMAX_TEXT_OVERLAY_URL, "");
                Global.StreamBoostMax_Text_OverlayUrl = "";
                return;
            }

            if (InitStreamBoostMax_Text(sUrl))
            {
                tb.Enabled = false;
            }
        }

        private void BtInitStreamBoostMax_Video_Click()
        {
            var tb = Tb_StreamBoostMaxVideoURL;
            string sUrl = tb.Text;
            if (string.IsNullOrEmpty(sUrl))
            {
                // 清空輸入時，一併清除已保存的設定
                Setting.Save(Setting.kSTREAMBOOSTMAX_VIDEO_OVERLAY_URL, "");
                Global.StreamBoostMax_Video_OverlayUrl = "";
                return;
            }

            if (InitStreamBoostMax_Video(sUrl))
            {
                tb.Enabled = false;
            }
        }*/

        private void BtnEnterMonitor_Click(object sender, EventArgs e)
        {
            BtInitECPay_Click();
            BtInitOPay_Click();
            BtInitStreamLabs_Click();
            BtInitHiveBee_Click();
            BtInitSoundAlerts_Click();
            //BtInitStreamBoostMax_Text_Click();
            //BtInitStreamBoostMax_Video_Click();

            if (!Global.IsEnableAnyService())
            {
                Global.ShowError("請至少初始化一種服務");
                return;
            }
            if (!Global.IsEnableAllService() && MessageBox.Show("有服務尚未初始化，是否繼續？", "DonateMonitor", MessageBoxButtons.YesNo) == DialogResult.No)
                return;
            this.Close();
            Global._bExit = false;
        }

        private void Startup_FormClosing(object sender, FormClosingEventArgs e)
        {
            Global._bExit = true;
        }
    }
}
