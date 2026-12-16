// REVIVAL: The notice dialog (news list on the left, text and picture on the right). C# port of content/lua/NoticeUIPanel.lua, the
// revival's override of the original game's NoticeUIPanel.lua (build/extracted/2.1/lua/TextAsset); the Lua files stay on disk until
// the last cut-over step. The override differs from the original in one place only: the CN 1.6 notice item prefab has no OffBtn/Red
// (the unread dot), so the dot is set only when the item has one.
//
// Prefab UI_Common_NewNotice_Dialog_Prefab (a Game.UI.UIMgr.LuaBaseDialogLayer, opened by NoticeWindows.OpenNotice): the news list
// (a LoopListView with the item prefab "Item": OnBtn / OffBtn, each with a Text) and the text / picture of the chosen news on the
// right. The first tab shows the news (NoticeController / NoticeModel: /usercenter/getNewNotify); the second tab (activities) is
// switched off: it shows a toast. The activity code is the original's and stays reachable from the manager's messages only.
//
// Items are numbered from 1 here, as in the Lua (the list view's own index is from 0).
//
// Not ported: m_TOGGLE_TAB_SELECT_ICON / m_TOGGLE_TAB_NORMAL_ICON (set, never used), FullUI (empty), the commented-out tab icon code.
using System;
using System.Collections.Generic;
using Revival.Game.Core;
using SuperScrollView;
using UnityEngine;
using UnityEngine.UI;
using AssetBundleManager = global::Game.Manager.AssetBundleManager;
using AudioMgr = global::Game.Manager.AudioMgr;
using HyperlinkText = global::Tools.HyperlinkText;
using LanguageMgr = global::Game.Manager.LanguageMgr;
using NoticeController = global::Game.Controller.NoticeController;
using NoticeModel = global::Game.Model.NoticeModel;
using ToastManage = global::Tools.ToastManage;
using ToggleButton = global::Tools.ToggleButton;
using Utility = global::Tools.Utility;

namespace Revival.Game.Notice
{
    public sealed class NoticePanel : NoticeWindow
    {
        public const string AssetName = "UI_Common_NewNotice_Dialog_Prefab";
        public const string FullAssetName = "Assets/HotRes/UI/UI_Active/UI_Common_NewNotice_Dialog_Prefab.prefab";

        // the controls of one list item (m_ItemTranList[index])
        sealed class ItemRefs
        {
            public Button OffBtn;
            public Transform OnBtn;
            public Text TitleTxtOn;
            public Text TitleTxtOff;
            public Transform Red;   // null in the CN 1.6 prefab
        }

        // m_NoticelistData / m_ActivelistData: the news and the activity rows of the list (item index - 1)
        List<NoticeModel.Notice> _noticeList = new List<NoticeModel.Notice>();
        List<ActivityEntry> _activeList = new List<ActivityEntry>();
        // m_ActiveContenlistPanel: the activity panels loaded into the dialog, by activity type
        Dictionary<int, Active2Panel> _activeContentPanels = new Dictionary<int, Active2Panel>();
        // m_ItemTranList
        Dictionary<int, ItemRefs> _itemTranList = new Dictionary<int, ItemRefs>();
        int _recordOldClickActivityType;   // the activity panel shown before
        int _currSelectType = MapDefine.ActiveType.Notice;

        LoopListView _leftScrollView;
        HyperlinkText _textContent;
        Button _contextBgImgBg;
        Image _contextBgImg;
        RectTransform _context;
        ToggleButton _tab1Btn;
        ToggleButton _tab2Btn;
        Transform _tab1BtnSelectObj;
        Transform _tab1BtnNormalObj;
        Transform _tab2BtnSelectObj;
        Transform _tab2BtnNormalObj;
        Transform _panelParentTrans;

        // OnClick_CloseBtn, OnClick_ExitPanelBtn, OnValueChanged_tab1Btn, OnValueChanged_tab2Btn, OnEvent_UpdateLeftScrollView,
        // OnEvent_UpdateLeftScrollViewItem (Window:RegisterEvent found them by name)
        protected override void RegisterEvents()
        {
            OnClick("CloseBtn", OnClickCloseBtn);
            OnClick("ExitPanelBtn", OnClickExitPanelBtn);
            OnValueChanged("tab1Btn", OnValueChangedTab1Btn);
            OnValueChanged("tab2Btn", OnValueChangedTab2Btn);
            OnEvent(EventID.UpdateLeftScrollView, OnEventUpdateLeftScrollView);
            OnEvent(EventID.UpdateLeftScrollViewItem, OnEventUpdateLeftScrollViewItem);
        }

        void OnInitPanel()
        {
            _noticeList = new List<NoticeModel.Notice>();   // saves the news
            _activeList = new List<ActivityEntry>();
            _activeContentPanels = new Dictionary<int, Active2Panel>();
            _itemTranList = new Dictionary<int, ItemRefs>();   // records the list item components
            _recordOldClickActivityType = 0;   // the activity panel shown before
            _currSelectType = MapDefine.ActiveType.Notice;
        }

        void OnGetComponent()
        {
            _leftScrollView = Find<LoopListView>("Panel/Bg/PanelLeft/Scroll View");
            _textContent = Find<HyperlinkText>("Panel/Bg/PanelRight/Scroll View/Viewport/Content/Panel/TxtMsg");
            _contextBgImgBg = Find<Button>("Panel/Bg/PanelRight/Scroll View/Viewport/Content/Panel/ImageBg");
            _contextBgImg = Find<Image>("Panel/Bg/PanelRight/Scroll View/Viewport/Content/Panel/ImageBg/Image");
            _context = Find<RectTransform>("Panel/Bg/PanelRight/Scroll View/Viewport/Content/Panel");
            _tab1Btn = Find<ToggleButton>("Panel/Bg/ToggleGroup/tab1Btn");
            _tab2Btn = Find<ToggleButton>("Panel/Bg/ToggleGroup/tab2Btn");
            _tab1BtnSelectObj = FindChildPath("Panel/Bg/ToggleGroup/tab1Btn/SelectObj");
            _tab1BtnNormalObj = FindChildPath("Panel/Bg/ToggleGroup/tab1Btn/NormalObj");
            _tab2BtnSelectObj = FindChildPath("Panel/Bg/ToggleGroup/tab2Btn/SelectObj");
            _tab2BtnNormalObj = FindChildPath("Panel/Bg/ToggleGroup/tab2Btn/NormalObj");
            _panelParentTrans = FindChildPath("Panel/Bg/PanelRight/Content");
        }

        public override void OnOpen()
        {
            OnGetComponent();
            OnInitPanel();
            // FullUI: empty in the original (the tab texts come from the prefab)

            OnInitLeftScrollView(0);
            OnValueChangedTab1Btn();
        }

        // ------------------------------------------------------------------------------------------------------- the list
        void OnInitLeftScrollView(int count)
        {
            _leftScrollView.ClearSnapData();
            _leftScrollView.InitListView(count, delegate (LoopListView leftScrollView, int index)
            {
                LoopListViewItem item = leftScrollView.NewListViewItem("Item");
                OnInitItem(item, index + 1);
                return item;
            });
        }

        // the "Text" of a button; the client renames it "Text_AutoReSize" at runtime
        static Text TextOf(Transform item, string button)
        {
            Transform t = item.Find(button + "/Text_AutoReSize");
            if (t == null)
            {
                t = item.Find(button + "/Text");
            }
            return t != null ? t.GetComponent<Text>() : null;
        }

        void OnGetItemComponent(Component obj, int index)
        {
            ItemRefs r = new ItemRefs();
            _itemTranList[index] = r;
            r.OffBtn = obj.transform.Find("OffBtn").GetComponent<Button>();
            r.OnBtn = obj.transform.Find("OnBtn");
            r.TitleTxtOn = TextOf(obj.transform, "OnBtn");
            r.TitleTxtOff = TextOf(obj.transform, "OffBtn");
            r.Red = obj.transform.Find("OffBtn/Red");

            r.OffBtn.onClick.RemoveAllListeners();
            r.OffBtn.onClick.AddListener(delegate
            {
                AudioMgr.PlayEffect(MapDefine.CommonSound.Btn003);
                OnClickNotice(index);
            });
        }

        void OnInitItem(Component obj, int index)
        {
            OnGetItemComponent(obj, index);
            RefreshButtonStatus(index);
            ShowContentUI(index);
        }

        // the news / activity row of an item (null when there is none: the Lua tables gave nil)
        NoticeModel.Notice NoticeAt(int index)
        {
            return index >= 1 && index <= _noticeList.Count ? _noticeList[index - 1] : null;
        }

        ActivityEntry ActiveAt(int index)
        {
            return index >= 1 && index <= _activeList.Count ? _activeList[index - 1] : null;
        }

        void OnClickNotice(int index)
        {
            if (_currSelectType == MapDefine.ActiveType.Active)
            {
                if (ActiveAt(index) == null)
                {
                    return;
                }
                if (ActiveAt(index).IsOn)
                {
                    return;
                }
                for (int i = 1; i <= _activeList.Count; i++)
                {
                    _activeList[i - 1].IsOn = i == index;
                }
            }
            else
            {
                NoticeModel.Notice notice = NoticeAt(index);
                if (notice == null)
                {
                    return;
                }
                if ((int)notice.status == MapDefine.NoticeStatus.On)
                {
                    return;
                }
                global::Tools.Singleton<NoticeController>.Ref().RefreshNoticesStatus(notice.id);
            }

            _leftScrollView.RefreshAllShownItem();
            // ShowContentUI(index) is not called here: RefreshAllShownItem runs OnInitItem for every shown item
        }

        void RefreshButtonStatus(int index)
        {
            bool isOn;
            string title;
            bool unread;   // read == 0 (an activity row has no read value)
            if (_currSelectType == MapDefine.ActiveType.Active)
            {
                ActivityEntry entry = ActiveAt(index);
                if (entry == null)
                {
                    return;
                }
                isOn = entry.IsOn;
                title = entry.Title;
                unread = false;
            }
            else
            {
                NoticeModel.Notice notice = NoticeAt(index);
                if (notice == null)
                {
                    return;
                }
                isOn = (int)notice.status == MapDefine.NoticeStatus.On;
                title = notice.title;
                unread = notice.read == 0;
            }

            ItemRefs r;
            if (!_itemTranList.TryGetValue(index, out r))
            {
                return;
            }
            r.OnBtn.gameObject.SetActive(isOn);
            r.OffBtn.gameObject.SetActive(!isOn);
            if (r.TitleTxtOn != null)
            {
                r.TitleTxtOn.text = title;
            }
            if (r.TitleTxtOff != null)
            {
                r.TitleTxtOff.text = title;
            }
            // revival: CN 1.6 notice item prefab has no OffBtn/Red (unread dot)
            if (r.Red != null)
            {
                r.Red.gameObject.SetActive(unread);
            }
        }

        // -------------------------------------------------------------------------------------------------------- content
        void ShowContentUI(int index)
        {
            if (_currSelectType == MapDefine.ActiveType.Active)
            {
                ActivityEntry entry = ActiveAt(index);
                if (entry == null)
                {
                    return;
                }
                if (!entry.IsOn)
                {
                    return;
                }

                _textContent.text = "";
                int activityType = NoticeBoard.GetActivityType(entry.Data);
                Active2Panel content;
                if (!_activeContentPanels.TryGetValue(activityType, out content) || content == null)
                {
                    string activePanel = NoticeBoard.GetActivePanelFromActivityType(activityType);
                    content = NoticeBoard.GetChildPanel(activePanel, _panelParentTrans);
                    _activeContentPanels[activityType] = content;
                }

                if (content != null)
                {
                    content.GameObject.SetActive(entry.IsOn);
                    content.Enter(entry.Data);
                }

                Active2Panel old;
                if (_recordOldClickActivityType > 0 && _recordOldClickActivityType != activityType
                    && _activeContentPanels.TryGetValue(_recordOldClickActivityType, out old) && old != null)
                {
                    old.GameObject.SetActive(false);
                }

                _recordOldClickActivityType = activityType;
            }
            else
            {
                NoticeModel.Notice notice = NoticeAt(index);
                if (notice == null || (int)notice.status == MapDefine.NoticeStatus.Off)
                {
                    return;
                }

                ShowTextUI(index);
                GetImageByUrl(index);
            }

            RefreshButtonStatus(index);
        }

        void ShowTextUI(int index)
        {
            NoticeModel.Notice notice = NoticeAt(index);
            if (notice == null)
            {
                return;
            }
            _textContent.text = notice.content;
        }

        // the picture of the news (a URL, optionally "url|link": the picture opens the link) and the height of the text
        void GetImageByUrl(int index)
        {
            NoticeModel.Notice notice = NoticeAt(index);
            if (notice == null)
            {
                return;
            }

            RectTransform imgBgRectTransform = _contextBgImgBg.GetComponent<RectTransform>();
            imgBgRectTransform.sizeDelta = new Vector2(imgBgRectTransform.sizeDelta.x, 0f);
            _contextBgImg.rectTransform.sizeDelta = new Vector2(_contextBgImg.rectTransform.sizeDelta.x, 0f);

            string imageInfo = notice.image;

            // (the Lua compared with '' only: news without an image field would have tried to download "nil")
            if (string.IsNullOrEmpty(imageInfo))
            {
                _contextBgImgBg.gameObject.SetActive(false);
                RectTransform textContentRectTransform = _textContent.GetComponent<RectTransform>();
                textContentRectTransform.sizeDelta = new Vector2(textContentRectTransform.sizeDelta.x, _textContent.preferredHeight);
                _context.sizeDelta = new Vector2(_context.sizeDelta.x, _textContent.preferredHeight);
            }
            else
            {
                _contextBgImgBg.gameObject.SetActive(true);

                string[] imageInfos = imageInfo.Split('|');
                AssetBundleManager.Instance.DownFromURLSprite(imageInfos[0], _contextBgImg);
                _contextBgImgBg.onClick.RemoveAllListeners();
                if (imageInfos.Length > 1)
                {
                    string link = imageInfos[1];
                    _contextBgImgBg.onClick.AddListener(delegate
                    {
                        Utility.OpenURL(link);
                    });
                }
            }
        }

        // the select / normal look of the two tabs
        void ToggleChange()
        {
            _tab1BtnSelectObj.gameObject.SetActive(_tab1Btn.isOn);
            _tab1BtnNormalObj.gameObject.SetActive(!_tab1Btn.isOn);
            _tab2BtnSelectObj.gameObject.SetActive(_tab2Btn.isOn);
            _tab2BtnNormalObj.gameObject.SetActive(!_tab2Btn.isOn);
        }

        void RefreshListView(int count)
        {
            _leftScrollView.SetListItemCount(count, true);
            _leftScrollView.RefreshAllShownItem();
        }

        // ---------------------------------------------------------------------------------------------------------- events
        void OnClickCloseBtn()
        {
            AudioMgr.PlayEffect(MapDefine.CommonSound.Btn003);
            NoticeBoard.OnCloseNoticePanel();
        }

        void OnClickExitPanelBtn()
        {
            NoticeBoard.OnCloseNoticePanel();
        }

        // the news tab (also runs when the tab is left: the value is ignored, as in the Lua)
        void OnValueChangedTab1Btn()
        {
            if (_panelParentTrans != null)
            {
                _panelParentTrans.gameObject.SetActive(false);
            }

            _currSelectType = MapDefine.ActiveType.Notice;
            AudioMgr.PlayEffect(MapDefine.CommonSound.Btn003);
            NoticeBoard.CallCSharpReqNotice(GameObject);
            ToggleChange();
        }

        // the activity tab is switched off (the original's code: NoticeUIMgr.Reqrequest2501 and the Active type, kept in NoticeBoard)
        void OnValueChangedTab2Btn()
        {
            ToastManage.MakeUIText(LanguageMgr.LanguageUI("ui_common_tip_1"));
        }

        // the list: the news (or the activity rows) arrived
        void OnEventUpdateLeftScrollView(object[] args)
        {
            object param = args != null && args.Length > 0 ? args[0] : null;
            if (param == null)
            {
                Debug.Log("error NoticePanel OnEvent_UpdateLeftScrollView!");
                return;
            }

            int count;
            if (_currSelectType == MapDefine.ActiveType.Active)
            {
                List<ActivityEntry> entries = param as List<ActivityEntry>;
                if (entries == null)
                {
                    return;
                }
                _activeList = entries;
                count = entries.Count;
            }
            else
            {
                List<NoticeModel.Notice> notices = param as List<NoticeModel.Notice>;
                if (notices == null)
                {
                    return;
                }
                _noticeList = notices;
                count = notices.Count;
            }

            RefreshListView(count);
            // the first news is the one shown: marks it read (the Lua indexed [1] unchecked: an empty list was an error here)
            if (_noticeList.Count > 0)
            {
                global::Tools.Singleton<NoticeController>.Ref().RefreshNoticesStatus(_noticeList[0].id);
            }
        }

        // one list item to fill (NoticeBoard.InitLeftLoopListItem): { index, item }
        void OnEventUpdateLeftScrollViewItem(object[] args)
        {
            if (args == null || args.Length < 2 || !(args[0] is int) || !(args[1] is Component))
            {
                Debug.Log("error NoticePanel OnEvent_UpdateLeftScrollViewItem!");
                return;
            }
            OnInitItem((Component)args[1], (int)args[0]);
        }
    }
}
