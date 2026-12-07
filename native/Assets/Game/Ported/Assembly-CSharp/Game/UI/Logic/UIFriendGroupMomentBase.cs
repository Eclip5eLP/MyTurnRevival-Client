// Ported from the 2.1 arm64 build (Game.UI.Logic.UIFriendGroupMomentBase). All methods ported (incl. ctor field
// initializers).
// Note: SpriteState in this UGUI has highlighted/pressed/disabled (no selected); an enabled submit button shows
// pressedSprite, a disabled one disabledSprite, as in the original.
using Game.Config;
using Game.Manager;
using Game.UI.UIMgr;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public abstract class UIFriendGroupMomentBase : BaseDialogLayer, IUIFriendGroupMomentBase
	{
		public bool AllowEmpty;

		public InputField ContentInputField;

		public Text OverWordsLimitTxt;

		public Button SubmitButton;

		public Text SubmitButtonTxt;

		public Color NormalColor = Color.white;

		public Color DisabledColor = Color.gray;

		protected string Content
		{
			get
			{
				if (ContentInputField != null)
				{
					return ContentInputField.text;
				}
				return string.Empty;
			}
		}

		public abstract void OnSubmit();

		public override void OnEnter(Intent intent)
		{
			base.OnEnter(intent);
			InitUI();
			// REVIVAL: 2.1 only looks at the text when editing ends (a phone keyboard closing). On PC the field keeps the focus while
			// typing, so the grey button gave no hint that the text was fine: look at every change too.
			if (ContentInputField != null)
			{
				ContentInputField.onValueChanged.RemoveListener(OnContentChanged);
				ContentInputField.onValueChanged.AddListener(OnContentChanged);
			}
		}

		private void OnContentChanged(string text)
		{
			OnInputFieldEndEdit();
		}

		public void OnInputFieldEndEdit()
		{
			SetOverWordsLimitTxt();
			SetSubmitButtonEnabled();
			string content = Content;
			int places = Utility.CalculatePlaces(content);
			int max = int.Parse(LoadConfigMgr.GetGlobalConfig("maxCharFriendGroupMoment").value);
			SetSubmitButtonEnabled(places <= max && !string.IsNullOrEmpty(content));
			if (places - max > 0)
			{
				SetOverWordsLimitTxt(places - max);
			}
		}

		public void OnSubmitClicked()
		{
			if (ContentInputField == null)
			{
				return;
			}
			if (!AllowEmpty && string.IsNullOrEmpty(ContentInputField.text))
			{
				return;
			}
			if (!string.IsNullOrEmpty(ContentInputField.text) && Cfg_NameFilter_JsonReader.Replace(ContentInputField.text.Trim(), out string dest))
			{
				ContentInputField.text = dest;
				AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.UiCardError.ToString(), null, false, true);
				ToastManage.MakeUIText(LanguageMgr.LanguageUI("profile_21"));
				return;
			}
			OnSubmit();
		}

		public void OnCloseClicked()
		{
			OnClose();
		}

		protected abstract void OnClose();

		protected virtual void InitUI()
		{
			if (ContentInputField != null)
			{
				ContentInputField.text = string.Empty;
			}
		}

		protected void Reset()
		{
			SetOverWordsLimitTxt();
			SetSubmitButtonEnabled();
		}

		protected void SetOverWordsLimitTxt(int overWords = 0)
		{
			if (OverWordsLimitTxt != null)
			{
				OverWordsLimitTxt.text = overWords >= 1 ? string.Format(LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Post_Moment_Prefab_6"), overWords.ToString()) : string.Empty;
			}
		}

		protected void SetSubmitButtonEnabled(bool enabled = true)
		{
			if (SubmitButton != null)
			{
				SubmitButton.interactable = enabled;
				Image image = SubmitButton.image;
				image.sprite = enabled ? SubmitButton.spriteState.pressedSprite : SubmitButton.spriteState.disabledSprite;
			}
			if (SubmitButtonTxt != null)
			{
				SubmitButtonTxt.color = enabled ? NormalColor : DisabledColor;
			}
		}
	}
}
