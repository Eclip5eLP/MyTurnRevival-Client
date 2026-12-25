// tolua CustomSettings (upstream topameng/tolua 729e306, MIT) with the original game's export list: written by
// tools/native_tolua_settings.py from native/ToLuaTypes.txt (the wraps the 2.1 client had). Do not edit by hand.
using UnityEngine;
using System;
using System.Collections.Generic;
using LuaInterface;
using UnityEditor;

using BindType = ToLuaMenu.BindType;
using System.Reflection;

public static class CustomSettings
{
    public static string saveDir = Application.dataPath + "/Game/LuaWrap/";   // Revival: in the hot-update assembly    
    public static string toluaBaseType = Application.dataPath + "/ToLua/BaseType/";
    public static string baseLuaDir = Application.dataPath + "/ToLua/Lua/";
    public static string injectionFilesPath = Application.dataPath + "/ToLua/Injection/";

    //导出时强制做为静态类的类型(注意customTypeList 还要添加这个类型才能导出)
    //unity 有些类作为sealed class, 其实完全等价于静态类
    public static List<Type> staticClassTypes = new List<Type>
    {        
        typeof(UnityEngine.Application),
        typeof(UnityEngine.Time),
        typeof(UnityEngine.Screen),
        typeof(UnityEngine.SleepTimeout),
        typeof(UnityEngine.Input),
        typeof(UnityEngine.Resources),
        typeof(UnityEngine.Physics),
        typeof(UnityEngine.RenderSettings),
        typeof(UnityEngine.QualitySettings),
        typeof(UnityEngine.GL),
        typeof(UnityEngine.Graphics),
    };

    //附加导出委托类型(在导出委托时, customTypeList 中牵扯的委托类型都会导出， 无需写在这里)
    public static DelegateType[] customDelegateList = 
    {        
        _DT(typeof(Action)),                
        _DT(typeof(UnityEngine.Events.UnityAction)),
        _DT(typeof(System.Predicate<int>)),
        _DT(typeof(System.Action<int>)),
        _DT(typeof(System.Comparison<int>)),
        _DT(typeof(System.Func<int, int>)),
    };

    //在这里添加你要导出注册到lua的类型列表
    public static BindType[] customTypeList =
    {
        _GT(typeof(Game.Config.CfgFileBase)),
        _GT(typeof(Game.Config.Cfg_ActiveLevel_JsonData)),
        _GT(typeof(Game.Config.Cfg_ActiveLevel_JsonReader)),
        _GT(typeof(Game.Config.Cfg_ActiveReward_JsonData)),
        _GT(typeof(Game.Config.Cfg_ActiveReward_JsonReader)),
        _GT(typeof(Game.Config.Cfg_ActivityCon_JsonData)),
        _GT(typeof(Game.Config.Cfg_ActivityCon_JsonReader)),
        _GT(typeof(Game.Config.Cfg_Activity_JsonData)),
        _GT(typeof(Game.Config.Cfg_Activity_JsonReader)),
        _GT(typeof(Game.Config.Cfg_ArenaNPC_JsonData)),
        _GT(typeof(Game.Config.Cfg_ArenaNPC_JsonReader)),
        _GT(typeof(Game.Config.Cfg_ArenaRank_JsonData)),
        _GT(typeof(Game.Config.Cfg_ArenaRank_JsonReader)),
        _GT(typeof(Game.Config.Cfg_ArenaStarLvUp_JsonData)),
        _GT(typeof(Game.Config.Cfg_ArenaStarLvUp_JsonReader)),
        _GT(typeof(Game.Config.Cfg_ArenaStarTotal_JsonData)),
        _GT(typeof(Game.Config.Cfg_ArenaStarTotal_JsonReader)),
        _GT(typeof(Game.Config.Cfg_ArenaStar_JsonData)),
        _GT(typeof(Game.Config.Cfg_ArenaStar_JsonReader)),
        _GT(typeof(Game.Config.Cfg_ArenaTask_JsonData)),
        _GT(typeof(Game.Config.Cfg_ArenaTask_JsonReader)),
        _GT(typeof(Game.Config.Cfg_Audio_JsonData)),
        _GT(typeof(Game.Config.Cfg_Audio_JsonReader)),
        _GT(typeof(Game.Config.Cfg_Award_JsonData)),
        _GT(typeof(Game.Config.Cfg_Award_JsonReader)),
        _GT(typeof(Game.Config.Cfg_BattleChat_JsonData)),
        _GT(typeof(Game.Config.Cfg_BattleChat_JsonReader)),
        _GT(typeof(Game.Config.Cfg_BattleScene_JsonData)),
        _GT(typeof(Game.Config.Cfg_BattleScene_JsonReader)),
        _GT(typeof(Game.Config.Cfg_CardPack_JsonData)),
        _GT(typeof(Game.Config.Cfg_CardPack_JsonReader)),
        _GT(typeof(Game.Config.Cfg_DailyCycleTask_JsonData)),
        _GT(typeof(Game.Config.Cfg_DailyCycleTask_JsonReader)),
        _GT(typeof(Game.Config.Cfg_Dialogue_JsonData)),
        _GT(typeof(Game.Config.Cfg_Dialogue_JsonReader)),
        _GT(typeof(Game.Config.Cfg_Discount_JsonData)),
        _GT(typeof(Game.Config.Cfg_Discount_JsonReader)),
        _GT(typeof(Game.Config.Cfg_Draw_JsonData)),
        _GT(typeof(Game.Config.Cfg_Draw_JsonReader)),
        _GT(typeof(Game.Config.Cfg_Emotion_JsonData)),
        _GT(typeof(Game.Config.Cfg_Emotion_JsonReader)),
        _GT(typeof(Game.Config.Cfg_EquipLvUp_JsonData)),
        _GT(typeof(Game.Config.Cfg_EquipLvUp_JsonReader)),
        _GT(typeof(Game.Config.Cfg_Equip_JsonData)),
        _GT(typeof(Game.Config.Cfg_Equip_JsonReader)),
        _GT(typeof(Game.Config.Cfg_GlobalConfig_JsonData)),
        _GT(typeof(Game.Config.Cfg_GlobalConfig_JsonReader)),
        _GT(typeof(Game.Config.Cfg_HeroLvUp_JsonData)),
        _GT(typeof(Game.Config.Cfg_HeroLvUp_JsonReader)),
        _GT(typeof(Game.Config.Cfg_HeroSkin_JsonData)),
        _GT(typeof(Game.Config.Cfg_HeroSkin_JsonReader)),
        _GT(typeof(Game.Config.Cfg_HeroStory_JsonData)),
        _GT(typeof(Game.Config.Cfg_HeroStory_JsonReader)),
        _GT(typeof(Game.Config.Cfg_Hero_JsonData)),
        _GT(typeof(Game.Config.Cfg_Hero_JsonReader)),
        _GT(typeof(Game.Config.Cfg_Item_JsonData)),
        _GT(typeof(Game.Config.Cfg_Item_JsonReader)),
        _GT(typeof(Game.Config.Cfg_KeyWord_JsonData)),
        _GT(typeof(Game.Config.Cfg_KeyWord_JsonReader)),
        _GT(typeof(Game.Config.Cfg_LanguageErrorCode_JsonData)),
        _GT(typeof(Game.Config.Cfg_LanguageErrorCode_JsonReader)),
        _GT(typeof(Game.Config.Cfg_LanguageName_JsonData)),
        _GT(typeof(Game.Config.Cfg_LanguageName_JsonReader)),
        _GT(typeof(Game.Config.Cfg_LanguageUi_JsonData)),
        _GT(typeof(Game.Config.Cfg_LanguageUi_JsonReader)),
        _GT(typeof(Game.Config.Cfg_Language_JsonData)),
        _GT(typeof(Game.Config.Cfg_Language_JsonReader)),
        _GT(typeof(Game.Config.Cfg_Level_JsonData)),
        _GT(typeof(Game.Config.Cfg_Level_JsonReader)),
        _GT(typeof(Game.Config.Cfg_LoadingTips_JsonData)),
        _GT(typeof(Game.Config.Cfg_LoadingTips_JsonReader)),
        _GT(typeof(Game.Config.Cfg_MainTask_JsonData)),
        _GT(typeof(Game.Config.Cfg_MainTask_JsonReader)),
        _GT(typeof(Game.Config.Cfg_NameFilter_JsonData)),
        _GT(typeof(Game.Config.Cfg_NameFilter_JsonReader)),
        _GT(typeof(Game.Config.Cfg_NameRandom_JsonData)),
        _GT(typeof(Game.Config.Cfg_NameRandom_JsonReader)),
        _GT(typeof(Game.Config.Cfg_NewerLevel_JsonData)),
        _GT(typeof(Game.Config.Cfg_NewerLevel_JsonReader)),
        _GT(typeof(Game.Config.Cfg_PlayerLevel_JsonData)),
        _GT(typeof(Game.Config.Cfg_PlayerLevel_JsonReader)),
        _GT(typeof(Game.Config.Cfg_RankReward_JsonData)),
        _GT(typeof(Game.Config.Cfg_RankReward_JsonReader)),
        _GT(typeof(Game.Config.Cfg_Rank_JsonData)),
        _GT(typeof(Game.Config.Cfg_Rank_JsonReader)),
        _GT(typeof(Game.Config.Cfg_Recharge_JsonData)),
        _GT(typeof(Game.Config.Cfg_Recharge_JsonReader)),
        _GT(typeof(Game.Config.Cfg_SceneBundle_JsonData)),
        _GT(typeof(Game.Config.Cfg_SceneBundle_JsonReader)),
        _GT(typeof(Game.Config.Cfg_SelectAward_JsonData)),
        _GT(typeof(Game.Config.Cfg_SelectAward_JsonReader)),
        _GT(typeof(Game.Config.Cfg_Shop_JsonData)),
        _GT(typeof(Game.Config.Cfg_Shop_JsonReader)),
        _GT(typeof(Game.Config.Cfg_SkillDefine_JsonData)),
        _GT(typeof(Game.Config.Cfg_SkillDefine_JsonReader)),
        _GT(typeof(Game.Config.Cfg_SkillEffect_JsonData)),
        _GT(typeof(Game.Config.Cfg_SkillEffect_JsonReader)),
        _GT(typeof(Game.Config.Cfg_SkillState_JsonData)),
        _GT(typeof(Game.Config.Cfg_SkillState_JsonReader)),
        _GT(typeof(Game.Config.Cfg_SystemOpen_JsonData)),
        _GT(typeof(Game.Config.Cfg_SystemOpen_JsonReader)),
        _GT(typeof(Game.Controller.AwardController)),
        _GT(typeof(Game.Controller.NoticeController)),
        _GT(typeof(Game.Manager.AssetBundleManager)),
        _GT(typeof(Game.Manager.AudioMgr)),
        _GT(typeof(Game.Manager.ByteBuffer)),
        _GT(typeof(Game.Manager.CfgMgr)),
        _GT(typeof(Game.Manager.LanguageMgr)),
        _GT(typeof(Game.Manager.Net.HttpMgr)),
        _GT(typeof(Game.Manager.PBNetMgr)),
        _GT(typeof(Game.Manager.RecycleAsset)),
        _GT(typeof(Game.Model.BaseModel)),
        _GT(typeof(Game.Model.NoticeModel)),
        _GT(typeof(Game.Model.NoticeModel.Notice)),
        _GT(typeof(Game.UI.Logic.UIMainNoticeItem)),
        _GT(typeof(Game.UI.UIMgr.GameSceneManager)),
        _GT(typeof(Game.UI.UIMgr.LayerManager)),
        _GT(typeof(Google.Protobuf.Collections.RepeatedField<Protocol.CAwardMsg>)),
        _GT(typeof(LuaInterface.Debugger)).SetNameSpace(null),
        _GT(typeof(LuaInterface.InjectType)),
        _GT(typeof(LuaInterface.LuaInjectionStation)),
        _GT(typeof(Protocol.ActivityUserData)),
        _GT(typeof(Protocol.CAwardMsg)),
        _GT(typeof(SuperScrollView.LoopListView)),
        _GT(typeof(SuperScrollView.LoopListViewItem)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_ActiveLevel_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_ActiveReward_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_ActivityCon_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_Activity_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_ArenaNPC_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_ArenaRank_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_ArenaStarLvUp_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_ArenaStarTotal_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_ArenaStar_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_ArenaTask_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_Audio_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_Award_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_BattleChat_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_BattleScene_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_CardPack_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_DailyCycleTask_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_Dialogue_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_Discount_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_Draw_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_Emotion_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_EquipLvUp_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_Equip_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_GlobalConfig_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_HeroLvUp_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_HeroSkin_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_HeroStory_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_Hero_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_Item_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_KeyWord_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_LanguageErrorCode_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_LanguageName_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_LanguageUi_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_Language_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_Level_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_LoadingTips_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_MainTask_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_NameFilter_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_NameRandom_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_NewerLevel_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_PlayerLevel_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_RankReward_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_Rank_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_Recharge_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_SceneBundle_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_SelectAward_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_Shop_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_SkillDefine_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_SkillEffect_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_SkillState_JsonData>)),
        _GT(typeof(System.Collections.Generic.Dictionary<int, Game.Config.Cfg_SystemOpen_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_ActiveLevel_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_ActiveReward_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_ActivityCon_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_Activity_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_ArenaNPC_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_ArenaRank_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_ArenaStarLvUp_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_ArenaStarTotal_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_ArenaStar_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_ArenaTask_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_Audio_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_Award_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_BattleChat_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_BattleScene_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_CardPack_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_DailyCycleTask_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_Dialogue_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_Discount_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_Draw_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_Emotion_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_EquipLvUp_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_Equip_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_GlobalConfig_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_HeroLvUp_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_HeroSkin_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_HeroStory_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_Hero_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_Item_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_KeyWord_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_LanguageErrorCode_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_LanguageName_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_LanguageUi_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_Language_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_Level_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_LoadingTips_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_MainTask_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_NameFilter_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_NameRandom_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_NewerLevel_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_PlayerLevel_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_RankReward_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_Rank_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_Recharge_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_SceneBundle_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_SelectAward_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_Shop_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_SkillDefine_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_SkillEffect_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_SkillState_JsonData>)),
        _GT(typeof(System.Collections.Generic.KeyValuePair<int, Game.Config.Cfg_SystemOpen_JsonData>)),
        _GT(typeof(System.Collections.Generic.List<Game.Model.NoticeModel.Notice>)),
        _GT(typeof(System.Collections.Generic.List<Protocol.ActivityUserData>)),
        _GT(typeof(Tools.HyperlinkText)),
        _GT(typeof(Tools.Singleton<Game.Controller.NoticeController>)),
        _GT(typeof(Tools.Singleton<Game.Manager.CfgMgr>)),
        _GT(typeof(Tools.Singleton<Game.Manager.Net.HttpMgr>)),
        _GT(typeof(Tools.Singleton<Game.Manager.PBNetMgr>)),
        _GT(typeof(Tools.Singleton<Game.Model.NoticeModel>)),
        _GT(typeof(Tools.Singleton<Tools.TimeTools>)),
        _GT(typeof(Tools.TimeTools)),
        _GT(typeof(Tools.ToastManage)),
        _GT(typeof(Tools.ToggleButton)),
        _GT(typeof(Tools.UITools)),
        _GT(typeof(Tools.Utility)),
        _GT(typeof(UnityEngine.Animation)),
        _GT(typeof(UnityEngine.AnimationBlendMode)),
        _GT(typeof(UnityEngine.AnimationClip)),
        _GT(typeof(UnityEngine.AnimationState)),
        _GT(typeof(UnityEngine.Animator)),
        _GT(typeof(UnityEngine.Application)),
        _GT(typeof(UnityEngine.AsyncOperation)),
        _GT(typeof(UnityEngine.AudioBehaviour)),
        _GT(typeof(UnityEngine.AudioClip)),
        _GT(typeof(UnityEngine.AudioSource)),
        _GT(typeof(UnityEngine.Behaviour)),
        _GT(typeof(UnityEngine.BoxCollider)),
        _GT(typeof(UnityEngine.Camera)),
        _GT(typeof(UnityEngine.CameraClearFlags)),
        _GT(typeof(UnityEngine.Canvas)),
        _GT(typeof(UnityEngine.CanvasGroup)),
        _GT(typeof(UnityEngine.CanvasRenderer)),
        _GT(typeof(UnityEngine.CapsuleCollider)),
        _GT(typeof(UnityEngine.CharacterController)),
        _GT(typeof(UnityEngine.Collider)),
        _GT(typeof(UnityEngine.Component)),
        _GT(typeof(UnityEngine.Coroutine)),
        _GT(typeof(UnityEngine.EventSystems.UIBehaviour)),
        _GT(typeof(UnityEngine.Events.UnityEvent)),
        _GT(typeof(UnityEngine.Events.UnityEventBase)),
        _GT(typeof(UnityEngine.Events.UnityEvent<UnityEngine.Vector2>)),
        _GT(typeof(UnityEngine.Events.UnityEvent<bool>)),
        _GT(typeof(UnityEngine.Events.UnityEvent<float>)),
        _GT(typeof(UnityEngine.Events.UnityEvent<string>)),
        _GT(typeof(UnityEngine.GameObject)),
        _GT(typeof(UnityEngine.KeyCode)),
        _GT(typeof(UnityEngine.Light)),
        _GT(typeof(UnityEngine.LightType)),
        _GT(typeof(UnityEngine.Material)),
        _GT(typeof(UnityEngine.MeshCollider)),
        _GT(typeof(UnityEngine.MeshRenderer)),
        _GT(typeof(UnityEngine.MonoBehaviour)),
        _GT(typeof(UnityEngine.Networking.UnityWebRequest)),
        _GT(typeof(UnityEngine.ParticleSystem)),
        _GT(typeof(UnityEngine.Physics)),
        _GT(typeof(UnityEngine.PlayMode)),
        _GT(typeof(UnityEngine.QualitySettings)),
        _GT(typeof(UnityEngine.QueueMode)),
        _GT(typeof(UnityEngine.RectOffset)),
        _GT(typeof(UnityEngine.RectTransform)),
        _GT(typeof(UnityEngine.RenderSettings)),
        _GT(typeof(UnityEngine.RenderTexture)),
        _GT(typeof(UnityEngine.Renderer)),
        _GT(typeof(UnityEngine.Resources)),
        _GT(typeof(UnityEngine.Rigidbody)),
        _GT(typeof(UnityEngine.Screen)),
        _GT(typeof(UnityEngine.Shader)),
        _GT(typeof(UnityEngine.SkinnedMeshRenderer)),
        _GT(typeof(UnityEngine.SleepTimeout)),
        _GT(typeof(UnityEngine.Space)),
        _GT(typeof(UnityEngine.SphereCollider)),
        _GT(typeof(UnityEngine.Sprite)),
        _GT(typeof(UnityEngine.TextAnchor)),
        _GT(typeof(UnityEngine.Texture)),
        _GT(typeof(UnityEngine.Texture2D)),
        _GT(typeof(UnityEngine.Time)),
        _GT(typeof(UnityEngine.TrackedReference)),
        _GT(typeof(UnityEngine.Transform)),
        _GT(typeof(UnityEngine.UI.Button)),
        _GT(typeof(UnityEngine.UI.Button.ButtonClickedEvent)),
        _GT(typeof(UnityEngine.UI.ContentSizeFitter)),
        _GT(typeof(UnityEngine.UI.Graphic)),
        _GT(typeof(UnityEngine.UI.HorizontalLayoutGroup)),
        _GT(typeof(UnityEngine.UI.HorizontalOrVerticalLayoutGroup)),
        _GT(typeof(UnityEngine.UI.Image)),
        _GT(typeof(UnityEngine.UI.InputField)),
        _GT(typeof(UnityEngine.UI.InputField.SubmitEvent)),
        _GT(typeof(UnityEngine.UI.LayoutElement)),
        _GT(typeof(UnityEngine.UI.LayoutGroup)),
        _GT(typeof(UnityEngine.UI.Mask)),
        _GT(typeof(UnityEngine.UI.MaskableGraphic)),
        _GT(typeof(UnityEngine.UI.RawImage)),
        _GT(typeof(UnityEngine.UI.ScrollRect)),
        _GT(typeof(UnityEngine.UI.ScrollRect.ScrollRectEvent)),
        _GT(typeof(UnityEngine.UI.Selectable)),
        _GT(typeof(UnityEngine.UI.Selectable.Transition)),
        _GT(typeof(UnityEngine.UI.Slider)),
        _GT(typeof(UnityEngine.UI.Slider.SliderEvent)),
        _GT(typeof(UnityEngine.UI.Text)),
        _GT(typeof(UnityEngine.UI.Toggle)),
        _GT(typeof(UnityEngine.UI.ToggleGroup)),
        _GT(typeof(UnityEngine.UI.Toggle.ToggleEvent)),
        _GT(typeof(UnityEngine.UI.VerticalLayoutGroup)),
        _GT(typeof(UnityEngine.WrapMode)),
        _GT(typeof(Revival.Game.NameBadges)),   // revival
        _GT(typeof(Revival.Game.BossDeck)),   // revival
        _GT(typeof(Revival.Game.ProfileTap)),   // revival
        _GT(typeof(Revival.Game.BattleRooms)),   // revival
        _GT(typeof(Revival.Game.PreLink)),   // revival (the Link Account window's Log out)
        _GT(typeof(TMPro.TMP_Text)),   // revival
        _GT(typeof(TMPro.TextMeshProUGUI)),   // revival
        _GT(typeof(UnityEngine.UI.GridLayoutGroup)),   // revival
        _GT(typeof(LanguageTextTools)),   // revival
    };

    public static List<Type> dynamicList = new List<Type>()
    {
        typeof(MeshRenderer),
#if !UNITY_5_4_OR_NEWER
        typeof(ParticleEmitter),
        typeof(ParticleRenderer),
        typeof(ParticleAnimator),
#endif

        typeof(BoxCollider),
        typeof(MeshCollider),
        typeof(SphereCollider),
        typeof(CharacterController),
        typeof(CapsuleCollider),

        typeof(Animation),
        typeof(AnimationClip),
        typeof(AnimationState),
        typeof(RenderTexture),
        typeof(Rigidbody),
    };

    //重载函数，相同参数个数，相同位置out参数匹配出问题时, 需要强制匹配解决
    //使用方法参见例子14
    public static List<Type> outList = new List<Type>()
    {
        
    };
        
    //ngui优化，下面的类没有派生类，可以作为sealed class
    public static List<Type> sealedList = new List<Type>()
    {
        /*typeof(Transform),
        typeof(UIRoot),
        typeof(UICamera),
        typeof(UIViewport),
        typeof(UIPanel),
        typeof(UILabel),
        typeof(UIAnchor),
        typeof(UIAtlas),
        typeof(UIFont),
        typeof(UITexture),
        typeof(UISprite),
        typeof(UIGrid),
        typeof(UITable),
        typeof(UIWrapGrid),
        typeof(UIInput),
        typeof(UIScrollView),
        typeof(UIEventListener),
        typeof(UIScrollBar),
        typeof(UICenterOnChild),
        typeof(UIScrollView),        
        typeof(UIButton),
        typeof(UITextList),
        typeof(UIPlayTween),
        typeof(UIDragScrollView),
        typeof(UISpriteAnimation),
        typeof(UIWrapContent),
        typeof(TweenWidth),
        typeof(TweenAlpha),
        typeof(TweenColor),
        typeof(TweenRotation),
        typeof(TweenPosition),
        typeof(TweenScale),
        typeof(TweenHeight),
        typeof(TypewriterEffect),
        typeof(UIToggle),
        typeof(Localization),*/
    };

    public static BindType _GT(Type t)
    {
        return new BindType(t);
    }

    public static DelegateType _DT(Type t)
    {
        return new DelegateType(t);
    }    


    [MenuItem("Lua/Attach Profiler", false, 151)]
    static void AttachProfiler()
    {
        if (!Application.isPlaying)
        {
            EditorUtility.DisplayDialog("警告", "请在运行时执行此功能", "确定");
            return;
        }

        // (Revival: no LuaClient) AttachProfiler
    }

    [MenuItem("Lua/Detach Profiler", false, 152)]
    static void DetachProfiler()
    {
        if (!Application.isPlaying)
        {            
            return;
        }

        // (Revival: no LuaClient) DetachProfiler
    }
}
