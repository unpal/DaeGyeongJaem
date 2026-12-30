using Script.item;
using UnityEngine;
using UnityEngine.Animations.Rigging;

public class PlayerIK : MonoBehaviour
{
    [Header("IK Constraints")]
    [SerializeField] private TwoBoneIKConstraint RightHandIK;
    [SerializeField] private TwoBoneIKConstraint LeftHandIK;

    [Header("IK Targets")]
    [SerializeField] private Transform RightHandTarget;
    [SerializeField] private Transform LeftHandTarget;

    [Header("Item Anchor")]
    [SerializeField] private Transform ItemHoldAnchor;

    [Header("Settings")]
    [SerializeField] private float IKSpeed = 8f;

    private GameObject currentItem;
    private ItemGrip currentGrip;

    private float targetWeight;

    private void LateUpdate()
    {
        // Grip 위치를 IK Target에 반영
        if (currentGrip != null)
        {
            if (currentGrip.RightHandGrip != null)
            {
                RightHandTarget.SetPositionAndRotation(
                    currentGrip.RightHandGrip.position,
                    currentGrip.RightHandGrip.rotation
                );
            }

            if (currentGrip.LeftHandGrip != null)
            {
                LeftHandTarget.SetPositionAndRotation(
                    currentGrip.LeftHandGrip.position,
                    currentGrip.LeftHandGrip.rotation
                );
            }
        }

        // IK 가중치 부드럽게 변경
        float weight = Mathf.MoveTowards(
            RightHandIK.weight,
            targetWeight,
            Time.deltaTime * IKSpeed
        );

        RightHandIK.weight = weight;
        LeftHandIK.weight = weight;
    }

    public void SetSelectedItem(GameObject holdPrefab)
    {
        ClearItem();

        if (holdPrefab == null || ItemHoldAnchor == null)
            return;

        currentItem = Instantiate(holdPrefab, ItemHoldAnchor, false);
        currentItem.transform.localScale = new Vector3(0.01f, 0.01f, 0.01f);

        currentGrip = currentItem.GetComponent<ItemGrip>();

        if (currentGrip == null ||
            currentGrip.RightHandGrip == null ||
            currentGrip.LeftHandGrip == null)
        {
            Debug.LogWarning("HoldPrefab의 ItemGrip 설정을 확인해주세요.");
            ClearItem();
            return;
        }

        targetWeight = 1f;
    }

    public void ClearItem()
    {
        targetWeight = 0f;

        currentGrip = null;

        if (currentItem != null)
        {
            Destroy(currentItem);
            currentItem = null;
        }
    }
}