using Fusion;
using UnityEngine;

namespace Script.item.items
{
    // 기존 맵과의 호환을 위한 아이템. 기본 소생에는 필요하지 않다.
    public class ReviveItem : NetworkBehaviour, IItem
    {
        public Sprite itemSprite;

        [Networked] private NetworkBool IsCollected { get; set; }

        public ItemData _itemData => new ItemData("ReviveItem", 0f, itemSprite, OnUse);

        private void Awake()
        {
            ItemData.RegisterSprite("ReviveItem", itemSprite);
        }

        private void OnTriggerEnter(Collider other)
        {
            OnPickup(other.gameObject);
        }

        private void OnTriggerStay(Collider other) { OnPickup(other.gameObject); }

        private void OnCollisionEnter(Collision collision)
        {
            OnPickup(collision.gameObject);
        }

        public bool OnPickup(GameObject player)
        {
            if (!PrototypeWorldItem.AllowsPickup(this)) return false;
            if (Object == null || !Object.HasStateAuthority || IsCollected || player == null)
                return false;

            PlayerCondition condition = player.GetComponentInParent<PlayerCondition>();
            if (condition == null || !condition.AddReviveItem())
                return false;

            IsCollected = true;
            Runner.Despawn(Object);
            return true;
        }

        public void OnUse(PlayerCondition condition)
        {
        }
    }
}
