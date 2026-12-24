// REVIVAL: replaces the Feiyu SDK (Game.SDK.SDKFeiyu + FYSDK2BridgeCallback) as SDKManager.GetInstance().
// Payments: the original SDKFeiyu.DoPay built an order (Product.CreateProduct + a JSON object) and handed it to the Feiyu
// Java SDK, which charged real money and later called FYSDK2BridgeCallback.FYCombinePayCallback({status, data.cp_order_id}).
// Here the same order JSON (same field names, value types and `extra` format; server/src/pay.ts parses them) is POSTed to
// the usercenter's /usercenter/pay, which charges crystals and delivers the product itself over the game connection
// (response1714 -> ShopController.OnRsp1714). Its reply {"code":0} means paid; anything else (or no reply) is a failure.
// The reply is handled as FYCombinePayCallback handled the SDK's callback (status "0" paid, "1" failed), called directly.
// Everything else is the non-SDK value of SDKFeiyu (account/support pages open the revival website).
// Note: inside namespace Revival.Game, "Game" means Revival.Game, so game classes are named through the usings.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Game;
using Game.Manager;
using Game.Model;
using Game.SDK;
using Game.UI.UIMgr;
using Tools;
using UnityEngine;
using UnityEngine.Networking;

namespace Revival.Game
{
    public class RevivalSdk : SDKInterface
    {
        public SDKState2 sdkState = SDKState2.LoginSucc;   // no SDK login: always "logged in" (callers only ask with an SDK)

        public void SetState(SDKState2 sdkState)
        {
            this.sdkState = sdkState;
        }

        public SDKState2 GetState()
        {
            return sdkState;
        }

        public void DoStart() { }

        public void DoInit() { }

        public void DoLogin() { }

        public void DoLogout() { }

        public void UnbindAccount() { }

        public void DoExitGame() { }

        public void AccountLinkChect() { }

        public void SetAcountLink(int state) { }

        public void DoSwitchAccount() { }

        public void DoUserCenter(int roleId, string roleName)
        {
            // The Feiyu account page is gone; open the revival website's account page (as the APK's RevivalWeb.userCenter)
            Application.OpenURL(RevivalSite() + "account.html");
        }

        public const string SupportUrl = "https://discord.gg/nCDUuaDCx7";   // "Contact support" (login screen, lobby menu)

        // Website from the login reply's appUrl (the server decides), else the live site
        private static string RevivalSite()
        {
            string url = Singleton<LoginModel>.Ref().appUrl;
            if (string.IsNullOrEmpty(url)) url = "https://myturn.eclip5e.com/";
            return url.EndsWith("/") ? url : url + "/";
        }

        public void GetCountryCode() { }

        // ---- payment ----

        // As SDKFeiyu.DoPay (SDK branch): order JSON, "reportStartCheckOut", then the SDK call (here: POST to the server).
        public Product DoPay(int rechargeID, string productId, string productName, int amountExchange, string currency, int currencyNum, int shopID = 0)
        {
            sdkState = SDKState2.PayBegin;
            Product product = Product.CreateProduct(rechargeID, productId, productName, amountExchange, currency, currencyNum);
            var data = new List<KeyValuePair<string, object>>();
            data.Add(Pair("roleId", product.roleId));
            data.Add(Pair("roleName", product.roleName));
            data.Add(Pair("roleLevel", "1"));
            data.Add(Pair("serverId", product.serverId));
            data.Add(Pair("serverName", product.serverName));
            data.Add(Pair("productId", product.productId));
            data.Add(Pair("productName", product.productName));
            data.Add(Pair("amount", product.currencyNum.ToString()));
            data.Add(Pair("orderId", product.orderId));
            data.Add(Pair("notifyURL", product.notifyURL));
            data.Add(Pair("vipLevel", "1"));
            if (SysPlatform.SDKArea == SysPlatform.SDKAreaEnum.CN)
            {
                data.Add(Pair("coinType", "CNY"));
                data.Add(Pair("extra", Extra(product, shopID)));
            }
            else if (SysPlatform.SDKArea == SysPlatform.SDKAreaEnum.Oversea)
            {
                data.Add(Pair("extra", Extra(product, shopID)));
                data.Add(Pair("amountExchange", product.amountExchange.ToString()));
                data.Add(Pair("currency", product.currency));
                data.Add(Pair("countryCode", product.countryCode));
            }
            SDKManager.AddSDKEvents("reportStartCheckOut", 0f, "");
            string json = ToJson(data);
            Debug.Log(string.Concat(new string[16]
            {
                "[Revival pay] doPay orderId:", product.orderId, ", productId:", product.productId, ", productName:", product.productName,
                ", ", string.Format("amount:{0}, ", product.currencyNum), string.Format("amountExchange:{0}, ", product.amountExchange),
                "currency:", product.currency, ", countryCode:", product.countryCode, "serverName:", product.serverName,
                string.Format("serverId:{0}", product.serverId)
            }));
            GameSceneManager host = GameSceneManager.GMonoBehaviourObj;
            if (host != null)
            {
                host.StartCoroutine(PostOrder(json, product.orderId));
            }
            else
            {
                Debug.LogWarning("[Revival pay] no coroutine host, order not sent");
                PayCallback("1", product.orderId);
            }
            return product;
        }

        // As SDKFeiyu.DoSubPay (SDK branch): DoPay with shopID 0.
        public Product DoSubPay(int rechargeID, string productId, string productName, int amountExchange, string currency, int currencyNum)
        {
            return DoPay(rechargeID, productId, productName, amountExchange, currency, currencyNum, 0);
        }

        // "productId;amountExchange;currency;rechargeID;serverId;roleId;shopID" (server/src/pay.ts reads [3] rechargeId, [6] shopId)
        private static string Extra(Product product, int shopID)
        {
            return string.Format("{0};{1};{2};{3};{4};{5};{6}", product.productId, product.amountExchange, product.currency, product.rechargeID, product.serverId, product.roleId, shopID);
        }

        private static KeyValuePair<string, object> Pair(string key, object value)
        {
            return new KeyValuePair<string, object>(key, value);
        }

        // FYSDK2JsonData: ints as JSON numbers, strings as JSON strings (null -> null)
        private static string ToJson(List<KeyValuePair<string, object>> data)
        {
            var sb = new StringBuilder("{");
            for (int i = 0; i < data.Count; i++)
            {
                if (i > 0) sb.Append(',');
                AppendString(sb, data[i].Key);
                sb.Append(':');
                object v = data[i].Value;
                if (v == null) sb.Append("null");
                else if (v is int) sb.Append(((int)v).ToString(System.Globalization.CultureInfo.InvariantCulture));
                else AppendString(sb, v.ToString());
            }
            return sb.Append('}').ToString();
        }

        private static void AppendString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        private IEnumerator PostOrder(string json, string orderId)
        {
            string url = RevivalConfig.Server + "/usercenter/pay";
            int code = 1;
            using (UnityWebRequest request = new UnityWebRequest(url, "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");
                request.timeout = 10;
                yield return request.SendWebRequest();
                if (request.result == UnityWebRequest.Result.Success)
                {
                    string text = request.downloadHandler.text ?? "";
                    Match m = Regex.Match(text, "\"code\"\\s*:\\s*(-?\\d+)");
                    if (!m.Success || !int.TryParse(m.Groups[1].Value, out code)) code = 1;
                    if (code != 0) Debug.LogWarning("[Revival pay] refused: " + text);
                }
                else
                {
                    Debug.LogWarning("[Revival pay] " + url + ": " + request.error);
                }
            }
            PayCallback(code == 0 ? "0" : "1", orderId);
        }

        // As FYSDK2BridgeCallback.FYCombinePayCallback({"status": status, "data": {"cp_order_id": orderId}}).
        private void PayCallback(string status, string orderId)
        {
            bool success;
            if ("0".Equals(status))
            {
                ToastManage.MakeUIText(LanguageMgr.LanguageUI("common_pay_success"));
                success = true;
            }
            else if ("11003".Equals(status))   // the SDK's "cancelled"; the server never answers it
            {
                ToastManage.MakeUIText(LanguageMgr.LanguageUI("common_pay_cancel"));
                SDKManager.AddSDKEvents("reportCancelPay", 0f, "");
                success = false;
            }
            else
            {
                ToastManage.MakeUIText(LanguageMgr.LanguageUI("common_pay_failed"));
                success = false;
            }
            Debug.Log("[Revival pay] PayCallback status=" + status + " orderId=" + orderId);
            if (!success)
            {
                UITools.HideCommonLoadingIcon();
            }
            UITools.DispatchMessage("SDK_Event_PayCallback", status, orderId);
        }

        // ---- the rest: SDKFeiyu's non-SDK values ----

        public void ServiceDoInit() { }

        public void ServiceShowService(int serverId, int playerId, string playerName, int playerLevel, int vipLevel, string gameVersion, string uuid, bool enterGame)
        {
            // The Feiyu support page is gone; players get help on the community Discord
            Application.OpenURL(SupportUrl);
        }

        public string GetDataAppId()
        {
            return "0";
        }

        public string GetChannelId()
        {
            return "2000";
        }

        public string GetPlatfromName()
        {
            return "feiyu";
        }

        public string GetDeviceId()
        {
            return "";
        }

        public void GetMigrationCode() { }

        public void QueryMigrationCode(string migrationCode) { }

        public void ConfirmMigrationCode(string migrationCode) { }

        public void EventGameActivity() { }

        public void EventInitSuccess() { }

        public void EventResourceLoad() { }

        public void EventLogin(string uuid) { }

        public void EventEnterGame() { }

        public void EventPaySucc(string amount) { }

        public void EventPayFail() { }

        public void EventRoleLevel(params object[] param) { }

        public void EventRoleChat(params object[] param) { }
    }
}
