// REVIVAL: a choice box (Star Pick: Silver / Gold hero, Skin) or Madust in a mail is opened when the mail is claimed: the original only looked for
// one kind of Madust, any other box landed in the bag, where nothing can open it. The server puts one such item into a mail at most.
using System;
using System.Collections.Generic;
using Game;
using Game.Config;
using Game.Controller;
using Game.Model;
using Game.UI.Logic;
using Protocol;

namespace Revival.Game
{
    public static class MailChoice
    {
        /// <summary>True: the mail holds something to pick and the picker is open; claim(selectId, animation) once it is picked.</summary>
        public static bool Open(List<MailModel.Attachment> attachments, Action<int, Constant.EnumAnimType> claim)
        {
            if (attachments == null) return false;
            foreach (MailModel.Attachment a in attachments)
            {
                Cfg_Item_JsonData item = a != null ? Cfg_Item_JsonReader.GetConfig(a.itemID) : null;
                if (item == null || (item.GetItemType() != ItemType.TargetedCard && item.GetItemType() != ItemType.Optional)) continue;
                bool dust = item.GetItemType() == ItemType.TargetedCard;
                UISelectAwardLayer.ResItemNum = a.itemNum;
                Google.Protobuf.Collections.RepeatedField<ItemRecord> options = ItemModelOptions(a, dust);
                if (options == null || options.Count < 1) return true;
                AwardController.ShowSelectAwardLayer(a.itemID, options, null, delegate(int id)
                {
                    if (id >= 1) claim(id, dust ? Constant.EnumAnimType.Merge : Constant.EnumAnimType.None);
                }, "", true, dust);
                return true;
            }
            return false;
        }

        static Google.Protobuf.Collections.RepeatedField<ItemRecord> ItemModelOptions(MailModel.Attachment a, bool dust)
        {
            return Tools.Singleton<ItemModel>.Ref().GetTargetedItems(a.itemID, dust ? a.itemNum : -1);
        }
    }
}
