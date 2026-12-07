// Ported from the 2.1 arm64 IL2CPP code (Game.Manager.RecyclePool). All methods ported, nothing left PORT?.
using System.Collections.Generic;
using UnityEngine;

namespace Game.Manager
{
	public class RecyclePool
	{
		private int cullAbove;

		private int cullMaxPerPass;

		private bool cullingActive;

		private List<RecycleAsset> mRecycleList = new List<RecycleAsset>();

		private List<RecycleAsset> mUseRecycleList = new List<RecycleAsset>();

		public int totalCount
		{
			get
			{
				return mRecycleList.Count + mUseRecycleList.Count;
			}
		}

		public void Clear()
		{
			for (int i = 0; i < mRecycleList.Count; i++)
			{
				RecycleAsset asset = mRecycleList[i];
				if (!(asset == null))
				{
					Object.Destroy(asset.gameObject);
				}
			}
			mRecycleList.Clear();
			mUseRecycleList.Clear();
			// The original nulls both lists: a cleared pool is dropped (see AssetBundleModel.ClearAssetRecyclePools).
			mRecycleList = null;
			mUseRecycleList = null;
		}

		public RecycleAsset GetRecycleAsset()
		{
			if (mRecycleList.Count == 0)
			{
				return null;
			}
			RecycleAsset asset = mRecycleList[0];
			mRecycleList.RemoveAt(0);
			mUseRecycleList.Add(asset);
			if (asset != null)
			{
				asset.transform.SetParent(null);
			}
			return asset;
		}

		public void DoRecycle(RecycleAsset obj)
		{
			if (obj == null)
			{
				return;
			}
			// REVIVAL: already in the pool (two owners released it): a second entry would hand one object to two users
			if (mRecycleList.Contains(obj))
			{
				return;
			}
			obj.OnRecycle();
			obj.gameObject.SetActive(false);
			if (AssetBundleManager.Instance != null)
			{
				obj.transform.SetParent(AssetBundleManager.Instance.RecycleRootTranform);
			}
			mRecycleList.Add(obj);
			mUseRecycleList.Remove(obj);
		}

		public void JudgeNeedClear(int maxCount)
		{
			if (totalCount > maxCount && !cullingActive)
			{
				cullingActive = true;
				cullAbove = maxCount;
				cullMaxPerPass = totalCount - maxCount;
				SelfClearPool();
			}
		}

		private void SelfClearPool()
		{
			while (mRecycleList.Count > cullAbove)
			{
				for (int i = 0; i < cullMaxPerPass; i++)
				{
					if (totalCount <= cullAbove)
					{
						break;
					}
					if (mRecycleList.Count >= 1)
					{
						RecycleAsset asset = mRecycleList[0];
						if (!(asset == null))
						{
							Object.Destroy(asset.gameObject);
							mRecycleList.RemoveAt(0);
						}
					}
				}
			}
			cullingActive = false;
		}
	}
}
