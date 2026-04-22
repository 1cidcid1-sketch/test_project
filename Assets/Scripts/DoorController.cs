using UnityEngine;
using System.Collections;
using System.Collections.Generic;

/// <summary>
/// 문 열기/닫기 컨트롤러 (Raycast 기반)
///
/// 카메라 중앙(크로스헤어)에서 쏜 레이가 이 오브젝트의 Collider에 직접
/// 닿았을 때만 F키로 상호작용합니다.
///   - 벽 뒤에 가려진 문은 레이가 벽에서 멈추기 때문에 자동으로 제외
///   - 여러 문/서랍이 가까이 있어도 "조준선이 닿은 하나"만 반응
///   - 트리거 콜라이더는 기본적으로 무시
///
/// 필수: 이 오브젝트 또는 자식에 Collider 컴포넌트가 있어야 합니다.
///
/// [순차 각도 모드]
/// openAngles에 "45, 90, 120" 처럼 콤마로 구분하여 입력하면
/// F키를 누를 때마다 다음 각도로 순차적으로 열립니다.
/// 마지막 각도에서 다시 F키를 누르면 닫힙니다.
/// </summary>
public class DoorController : MonoBehaviour
{
    public enum DoorType { Rotate, Slide }
    public enum DoorSide { Left, Right }

    [Header("=== 문 타입 ===")]
    [SerializeField] private DoorType doorType = DoorType.Rotate;

    [Header("=== 문 방향 ===")]
    [Tooltip("왼쪽 문(Left) 또는 오른쪽 문(Right)")]
    [SerializeField] private DoorSide doorSide = DoorSide.Left;

    [Header("=== 상호작용 설정 ===")]
    [Tooltip("레이캐스트 최대 거리 (월드 단위). 이 거리 안의 문만 조준 가능")]
    [SerializeField] private float interactionDistance = 3f;

    [Tooltip("상호작용 키")]
    [SerializeField] private KeyCode interactKey = KeyCode.F;

    [Tooltip("트리거 콜라이더도 감지할지 여부 (기본: 무시)")]
    [SerializeField] private QueryTriggerInteraction triggerInteraction = QueryTriggerInteraction.Ignore;

    [Header("=== 회전 설정 (Rotate) ===")]
    [Tooltip("열림 각도 (콤마로 구분하여 순차 각도 지정 가능, 예: 45, 90, 120)")]
    [SerializeField] private string openAngles = "90";

    [SerializeField] private Vector3 rotationAxis = Vector3.up;
    [SerializeField] private float rotationSpeed = 90f;

    [Header("=== 슬라이드 설정 (Slide) ===")]
    [Tooltip("슬라이드 방향 (로컬 기준)")]
    [SerializeField] private Vector3 slideDirection = Vector3.right;
    [Tooltip("슬라이드 이동 거리")]
    [SerializeField] private float slideDistance = 9f;
    [Tooltip("슬라이드 속도 (단위/초)")]
    [SerializeField] private float slideSpeed = 5f;

    [Header("=== UI 설정 ===")]
    [SerializeField] private int fontSize = 18;

    // ─── 공유 레이캐스트 캐시 (프레임당 1회만 수행) ───
    private const float RAYCAST_MAX_DISTANCE = 100f;
    private static int s_raycastFrame = -1;
    private static DoorController s_hitDoor;
    private static float s_hitDistance;

    // ─── 내부 상태 ───
    private bool _isAnimating = false;
    private bool _isTargeted = false;

    // 순차 각도 관련
    private float[] _angleSteps;
    private int _currentAngleIndex = -1; // -1 = 닫힘
    private Quaternion _closedRotation;

    // 슬라이드 관련
    private Vector3 _closedPosition;
    private Vector3 _openPosition;
    private bool _isOpen = false;

    // ─────────────────────────────────────────
    //  Unity 라이프사이클
    // ─────────────────────────────────────────

    private void Start()
    {
        _closedRotation = transform.localRotation;
        ParseAngles();

        if (doorType == DoorType.Slide)
        {
            _closedPosition = transform.localPosition;
            _openPosition = _closedPosition + slideDirection.normalized * slideDistance;
        }

        if (GetComponentInChildren<Collider>() == null)
        {
            Debug.LogWarning(
                $"[DoorController] '{name}' 에 Collider 가 없습니다. " +
                "레이캐스트 기반 상호작용을 위해 Collider 를 추가해 주세요.",
                this);
        }
    }

    private void Update()
    {
        UpdateSharedRaycast();

        _isTargeted =
            !_isAnimating &&
            s_hitDoor == this &&
            s_hitDistance <= interactionDistance;

        if (_isTargeted && Input.GetKeyDown(interactKey))
            Interact();
    }

    // ─────────────────────────────────────────
    //  공유 레이캐스트 (프레임당 1회)
    // ─────────────────────────────────────────

    private void UpdateSharedRaycast()
    {
        if (Time.frameCount == s_raycastFrame) return;
        s_raycastFrame = Time.frameCount;

        s_hitDoor = null;
        s_hitDistance = 0f;

        Camera cam = Camera.main;
        if (cam == null) return;

        // 화면 정중앙에서 카메라 Forward 방향으로 레이 발사
        Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));

        if (Physics.Raycast(ray, out RaycastHit hit, RAYCAST_MAX_DISTANCE, ~0, triggerInteraction))
        {
            // 콜라이더가 자식 메쉬에 있어도 부모의 DoorController 를 찾아줌
            s_hitDoor = hit.collider.GetComponentInParent<DoorController>();
            s_hitDistance = hit.distance;
        }
    }

    // ─────────────────────────────────────────
    //  상호작용
    // ─────────────────────────────────────────

    private void Interact()
    {
        if (_isAnimating) return;

        if (doorType == DoorType.Rotate)
            AdvanceToNextAngle();
        else
            StartCoroutine(AnimateSlide(!_isOpen));
    }

    private string GetPromptText()
    {
        string actionName = doorType == DoorType.Slide ? "슬라이드" : "문";
        string key = interactKey.ToString();

        if (doorType == DoorType.Rotate && _angleSteps != null && _angleSteps.Length > 1)
        {
            if (_currentAngleIndex < 0)
                return $"[{key}] {actionName} 열기 ({Mathf.Abs(_angleSteps[0]):F0}°)";
            else if (_currentAngleIndex >= _angleSteps.Length - 1)
                return $"[{key}] {actionName} 닫기";
            else
                return $"[{key}] {actionName} 더 열기 ({Mathf.Abs(_angleSteps[_currentAngleIndex + 1]):F0}°)";
        }
        return _isOpen ? $"[{key}] {actionName} 닫기" : $"[{key}] {actionName} 열기";
    }

    // ─────────────────────────────────────────
    //  각도 파싱
    // ─────────────────────────────────────────

    private void ParseAngles()
    {
        if (string.IsNullOrWhiteSpace(openAngles))
        {
            _angleSteps = new float[] { doorSide == DoorSide.Left ? 90f : -90f };
            return;
        }

        string[] parts = openAngles.Split(',');
        List<float> angles = new List<float>();

        foreach (string part in parts)
        {
            if (float.TryParse(part.Trim(), out float angle))
            {
                float signedAngle = doorSide == DoorSide.Left ? angle : -angle;
                angles.Add(signedAngle);
            }
        }

        _angleSteps = angles.Count == 0
            ? new float[] { doorSide == DoorSide.Left ? 90f : -90f }
            : angles.ToArray();
    }

    // ─────────────────────────────────────────
    //  회전 애니메이션
    // ─────────────────────────────────────────

    private void AdvanceToNextAngle()
    {
        int nextIndex = _currentAngleIndex + 1;
        if (nextIndex >= _angleSteps.Length)
            StartCoroutine(AnimateRotateToAngle(0f, -1));
        else
            StartCoroutine(AnimateRotateToAngle(_angleSteps[nextIndex], nextIndex));
    }

    private IEnumerator AnimateRotateToAngle(float targetAngle, int newIndex)
    {
        _isAnimating = true;
        Quaternion startRot = transform.localRotation;
        Quaternion endRot = _closedRotation * Quaternion.AngleAxis(targetAngle, rotationAxis);

        float totalAngle = Quaternion.Angle(startRot, endRot);
        float duration = totalAngle / rotationSpeed;
        if (duration < 0.01f) duration = 0.1f;
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            t = t * t * (3f - 2f * t);
            transform.localRotation = Quaternion.Slerp(startRot, endRot, t);
            yield return null;
        }
        transform.localRotation = endRot;
        _currentAngleIndex = newIndex;
        _isOpen = newIndex >= 0;
        _isAnimating = false;
    }

    // ─────────────────────────────────────────
    //  슬라이드 애니메이션
    // ─────────────────────────────────────────

    private IEnumerator AnimateSlide(bool opening)
    {
        _isAnimating = true;
        Vector3 startPos = transform.localPosition;
        Vector3 endPos = opening ? _openPosition : _closedPosition;
        float totalDist = Vector3.Distance(startPos, endPos);
        float duration = totalDist / slideSpeed;
        if (duration < 0.01f) duration = 0.5f;
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            t = t * t * (3f - 2f * t);
            transform.localPosition = Vector3.Lerp(startPos, endPos, t);
            yield return null;
        }
        transform.localPosition = endPos;
        _isOpen = opening;
        _isAnimating = false;
    }

    // ─────────────────────────────────────────
    //  화면 UI 힌트 (조준 중일 때만)
    // ─────────────────────────────────────────

    private void OnGUI()
    {
        if (!_isTargeted) return;

        string stateText = GetPromptText();

        GUIStyle style = new GUIStyle(GUI.skin.label)
        {
            fontSize = fontSize,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter
        };

        float cx = Screen.width / 2f;
        float cy = Screen.height / 2f + 40f;
        float w = 300f;
        float h = 30f;

        style.normal.textColor = new Color(0, 0, 0, 0.8f);
        GUI.Label(new Rect(cx - w / 2 + 1, cy - h / 2 + 1, w, h), stateText, style);
        style.normal.textColor = Color.white;
        GUI.Label(new Rect(cx - w / 2, cy - h / 2, w, h), stateText, style);
    }

    // ─────────────────────────────────────────
    //  Gizmo
    // ─────────────────────────────────────────

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0, 1, 0, 0.4f);
        Gizmos.DrawWireSphere(transform.position, interactionDistance);

        if (doorType == DoorType.Rotate && !string.IsNullOrWhiteSpace(openAngles))
        {
            string[] parts = openAngles.Split(',');
            List<float> parsed = new List<float>();
            foreach (string p in parts)
            {
                if (float.TryParse(p.Trim(), out float a))
                    parsed.Add(doorSide == DoorSide.Left ? a : -a);
            }

            if (parsed.Count > 0)
            {
                Quaternion baseRot = Application.isPlaying ? _closedRotation : transform.localRotation;
                for (int i = 0; i < parsed.Count; i++)
                {
                    float frac = (float)(i + 1) / parsed.Count;
                    Gizmos.color = new Color(1f, 1f - frac * 0.5f, 0f, 0.6f);
                    Quaternion stepRot = baseRot * Quaternion.AngleAxis(parsed[i], rotationAxis);
                    Gizmos.DrawRay(transform.position, (stepRot * Vector3.forward).normalized * 1.5f);
                }
            }
        }
        else if (doorType == DoorType.Slide)
        {
            Gizmos.color = new Color(0, 0.5f, 1f, 0.8f);
            Vector3 worldDir = transform.TransformDirection(slideDirection.normalized);
            Gizmos.DrawRay(transform.position, worldDir * slideDistance);
        }
    }
}
