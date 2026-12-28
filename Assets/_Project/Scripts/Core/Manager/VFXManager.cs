using Cysharp.Threading.Tasks.Triggers;
using System;
using System.Collections;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using Scripts.Core.DataStructure;
using Scripts.Core.Utils;

namespace Scripts.Core
{
	/// <summary>
	/// 1. 씬/스테이지 진입 전 필요한 VFX를 미리 로딩
	/// <br/>2. 게임 중 특정 VFX 요청이 오면 캐시에서 꺼내 재생
	/// <br/>3. 풀링 VFX는 재사용, 비풀링 VFX는 사용 후 파괴
	/// </summary>
	public class VFXManager : MonoBehaviour
	{
		public static VFXManager Instance;

		Transform _vfxParents;
		//게임플레이 중 VFX 사용목적 변수들
		//로드된 VFX 프리팹의 저장소
		private Dictionary<eVFXType, VFXEntity> _effectCache; 
		//씬에서 사용할 VFX 타입별 오브젝트 풀
		private Dictionary<eVFXType, ObjectPool<VFXEntity>> _VFXPools;
		//개별 VFX를 즉시 로딩했을 때의 단일 handle 저장소
		private Dictionary<eVFXType, AsyncOperationHandle<GameObject>> _Handles;

		private void Awake()
		{
			if (Instance == null)
			{
				Instance = this;
				Instance.Init();
				DontDestroyOnLoad(gameObject);
				return;
			}
			Destroy(this);
			return;
		}
		private void Init()
		{
			_effectCache = new Dictionary<eVFXType, VFXEntity>();
			_VFXPools = new Dictionary<eVFXType, ObjectPool<VFXEntity>>();
			_Handles = new Dictionary<eVFXType, AsyncOperationHandle<GameObject>>();
		}
		/// <summary>
		/// _effectCache에 로딩되어 있는 VFX 프리팹들을 보고, 풀링 대상이면 _VFXPools에 풀을 만드는 메서드
		/// </summary>
		public void OnEnterScene()
		{
			//기존 루트가 남아있으면 내부의 오브젝트들이 제거되지 않을 수 있어 정리하고 새로 만들어주기
			if (_vfxParents != null)
			{
				Destroy(_vfxParents.gameObject);
				_vfxParents = null;
			}
			GameObject obj = new GameObject("VFX_Root");
			_vfxParents = obj.transform;
			
			_VFXPools.Clear();
			
			foreach ((eVFXType id, VFXEntity vfxObj) in _effectCache)
			{
				//만약 pooling effect면, pooling해주기.
				if (CheckPoolingEffect(id))
				{
					ObjectPool<VFXEntity> objectPool = new ObjectPool<VFXEntity>();
					objectPool.Init((int)DEFAULT_VALUE.PoolingSize, _vfxParents, vfxObj);
					_VFXPools.Add(id, objectPool);
				}
			}
		}

		internal void CacheEffect(eVFXType id, GameObject prefab) => _effectCache[id] = prefab.GetComponent<VFXEntity>();

		/// <summary>
		/// 지정된 리소스ID로 효과를 연출하는 함수입니다. 
		/// 로딩시, Play하는 함수를 Callback으로 주면 됩니다.
		/// </summary>
		public void GetVFX(eVFXType id, Vector3 pos, Quaternion rotation, Action<VFXEntity> OnLoaded)
		{
			VFXEntity ret;
			bool IsCached;
			IsCached = TryLoadFromCache(id, pos, rotation, out ret);
			if (IsCached)
			{
				ret.SetId(id);
				ret.gameObject.SetActive(true);
				OnLoaded.Invoke(ret);
				return;
			}
			// Load하는걸 허용해준다!
			// Load하는 그 딜레이를 허용해줌. 혹은, Load되었을 때, 실행할 Callback을 던져줘야함. 
			RequestAsyncLoadAsset(id, pos, rotation, OnLoaded).Forget();
		}
		public void DestroyEffect(eVFXType id, VFXEntity vfx)
		{
			if (CheckPoolingEffect(id))
			{
				_VFXPools.TryGetValue(id, out ObjectPool<VFXEntity> pool);
				pool?.Release(vfx);
				return;
			}

			//일회성 이펙트였다면..
			Destroy(vfx.gameObject);
			unloadSingleVFX(id);
			_effectCache.Remove(id);
		}
		internal void ClearBatchCache()
		{
			_effectCache.Clear();
			_VFXPools.Clear();
		}

		public void unloadSingleVFX(eVFXType id)
		{
			bool flag;
			flag = _Handles.TryGetValue(id, out var handle);
			if (flag)
			{
				Addressables.Release(handle);
				_Handles.Remove(id);
			}
		}

		private bool TryLoadFromCache(eVFXType id, Vector3 pos, Quaternion rotation, out VFXEntity ret)
		{
			VFXEntity vfx;
			bool IsPrefabLoaded = _effectCache.TryGetValue(id, out vfx);
			if (!IsPrefabLoaded)
			{
				ret = default;
				return false;
			}
			InstantiateEffect(id, vfx, pos, rotation, out ret);
			return true;
		}
		private async UniTask RequestAsyncLoadAsset(eVFXType id, Vector3 pos, Quaternion rotation, Action<VFXEntity> OnLoaded)
		{
			try
			{
				GameObject loadedObj;
				
				//Load중에 또 요청하는 경우
				bool IsLoading = _Handles.TryGetValue(id, out AsyncOperationHandle<GameObject> handle);
				if (IsLoading)
				{
					CustomLogger.LogWarning("You requested to load while the system was already in a loading state.");
					return;
				}
				//처음 Load하는 경우
				CustomLogger.Log("You Request to load Asset!");
				handle = Addressables.LoadAssetAsync<GameObject>(id.ToString());
				_Handles.Add(id, handle);
				loadedObj = await handle.Task; // 어드레서블 로딩이 완료될때까지 대기
				
				//Callback으로 등록
				VFXEntity resourceVfx = loadedObj.GetComponent<VFXEntity>();
				CacheAssets(id, resourceVfx);
				//만약 pooling effect면, pooling해주기.
				if (CheckPoolingEffect(id))
				{
					ObjectPool<VFXEntity> objectpool = new ObjectPool<VFXEntity>();
					objectpool.Init((int)DEFAULT_VALUE.PoolingSize, _vfxParents, resourceVfx);
					_VFXPools.Add(id, objectpool);
				}

				InstantiateEffect(id, resourceVfx, pos, rotation, out VFXEntity instance);
				instance.SetId(id);
				OnLoaded?.Invoke(instance);
			}
			catch (OperationCanceledException)
			{
				CustomLogger.LogWarning($"[VFXManager] VFXAssets loading canceled: {id}");
			}
			catch (Exception ex)
			{
				CustomLogger.LogError($"[VFXManager] VFXAssets loading failed: {id}\n{ex}");
			}
		}
		private bool CheckPoolingEffect(eVFXType id)
		{
			if (((ulong)id & (ulong)AssetIdMask.VFX_NotPooling_MASK) == (ulong)AssetIdMask.VFX_NotPooling_MASK)
			{
				return false;
			}
			return true;
		}
		/// <summary> _effectCache에 새로운 VFX 오브젝트 추가</summary>
		private void CacheAssets(eVFXType id, VFXEntity obj)
		{
			if(!_effectCache.TryAdd(id, obj))
			{
				//디버깅용으로 필수는 아님
				CustomLogger.LogWarning($"[VFXManager] VFX already cached: {id}");
			}
		}
		public void Clear()
		{
			ClearBatchCache();
			foreach (var item in _Handles)
			{
				Addressables.Release(item.Value);
			}
			_Handles.Clear();
		}
		private void InstantiateEffect(eVFXType id, VFXEntity resource, Vector3 pos, Quaternion rotation, out VFXEntity vfx)
		{
			if (CheckPoolingEffect(id) == false)
			{
				CustomLogger.LogWarning("Instantiate VFX");
				vfx = GameObject.Instantiate<VFXEntity>(resource, pos, rotation);
			}
			else
			{
				vfx = _VFXPools[id].Alloc(pos, rotation);
			}
			return;
		}
	}
}

