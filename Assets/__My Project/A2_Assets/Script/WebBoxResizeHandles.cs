using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

public sealed class WebBoxResizeHandles : MonoBehaviour
{
    [System.Serializable]
    private struct SizeLimits
    {
        [Tooltip("X = width, Y = height, Z = depth (cm).")]
        public Vector3 minCm, maxCm;

        public SizeLimits(Vector3 min, Vector3 max)
        {
            minCm = min;
            maxCm = max;
        }

        public bool Valid()
        {
            for (int i = 0; i < 3; i++)
                if (!(minCm[i] > 0f && maxCm[i] >= minCm[i])) return false;
            return true;
        }
    }

    [SerializeField] private Camera webCamera;
    [SerializeField] private Camera xrCamera;
    [Tooltip("The XRInputEventRelay on the existing right-hand EZPZ XR Remote.")]
    [SerializeField] private XRInputEventRelay rightRemote;
    [Tooltip("Direct children. Position around a 1 m reference box with its bottom centre at the rig origin.")]
    [SerializeField] private Transform widthHandle, heightHandle, depthHandle;
    [SerializeField, Min(1f)] private float largeHandleScaleMultiplier = 1.8f;
    [Header("Estimate limits (cm)")]
    [SerializeField] private SizeLimits smallBox = new SizeLimits(Vector3.one * 3f, new Vector3(40, 65, 40));
    [SerializeField] private SizeLimits largeBox = new SizeLimits(Vector3.one * 10f, new Vector3(260, 210, 200));

    [Header("A1 handle feedback")]
    [SerializeField] private Material hoverMaterial, grabbedMaterial;

    private struct HandleVisual
    {
        public Renderer renderer;
        public Material normalMaterial;
        public Vector3 normalScale;
        public GameObject attention;
        public TMP_Text hint;
    }

    private readonly HandleVisual[] visuals = new HandleVisual[3];
    public bool HasGrabbedHandle { get; private set; }
    private Transform[] handles;
    private readonly Vector3[] layout = new Vector3[3];
    private readonly Vector3[] originalRootScale = new Vector3[3];
    private float largeHandleClearance;
    private MeshRenderer estimate;
    private SizeLimits limits;
    private float bottomY;
    private bool applyInitialLimits;
    private bool useLargeFrontLayout;
    private bool isCylinder;
    private bool useLargeCylinderLayout;
    private Vector2 cylinderScreenDirection;
    private float cylinderMouseMetres;
    private enum DragSource { None, Mouse, RightRemote }
    private RaycastInteractor xrInteractor;
    private DragSource dragSource;
    private int dragAxis;
    private Plane dragPlane;
    private Vector3 pressPoint, dragDirection;
    private float startSize;
    private enum MouseDepthGesture { Undecided, PullPush, AlongFace }
    private MouseDepthGesture mouseDepthGesture;
    private Vector2 depthMouseTravel;
    private float metresPerPixel;

    private void Awake() => Initialise();

    private void Initialise()
    {
        if (handles != null) return;
        handles = new[] { widthHandle, heightHandle, depthHandle };
        for (int i = 0; i < handles.Length; i++)
        {
            if (!handles[i] || handles[i].parent != transform) continue;
            layout[i] = handles[i].localPosition;
            originalRootScale[i] = handles[i].localScale;
            Transform visual = handles[i].Find("HandleVisual");
            if (visual && visual.TryGetComponent<Renderer>(out var renderer))
            {
                Transform group = visual.Find("AttentionGlowGroup");
                visuals[i] = new HandleVisual
                {
                    hint = handles[i].Find("HintLabel")?.GetComponentInChildren<TMP_Text>(true),
                    renderer = renderer, normalMaterial = renderer.sharedMaterial,
                    normalScale = visual.localScale, attention = group ? group.gameObject : null
                };
            }
            if (visuals[i].hint)
            {
                visuals[i].hint.raycastTarget = false;
                visuals[i].hint.textWrappingMode = TextWrappingModes.NoWrap;
                visuals[i].hint.transform.parent.gameObject.SetActive(false);
            }
            handles[i].gameObject.SetActive(false);
        }
    }

    public Transform PlacementGuideTemplate => widthHandle
        ? widthHandle.Find("HandleVisual/AttentionGlowGroup/GlowingGuide4Pot") : null;

    public void BeginEstimateGuidance() => HasGrabbedHandle = false;

    public void Bind(MeshRenderer target, bool small, bool cylinder = false)
    {
        Initialise();
        Unbind();
        limits = small ? smallBox : largeBox;
        isCylinder = cylinder;
        useLargeCylinderLayout = cylinder && !small;
        if (isCylinder)
        {
            // A circular footprint must satisfy both horizontal limits.
            limits.minCm.x = limits.minCm.z = Mathf.Max(limits.minCm.x, limits.minCm.z);
            limits.maxCm.x = limits.maxCm.z = Mathf.Min(limits.maxCm.x, limits.maxCm.z);
        }
        if (!limits.Valid() || !widthHandle || !heightHandle || !depthHandle ||
            widthHandle == heightHandle || widthHandle == depthHandle || heightHandle == depthHandle ||
            widthHandle.parent != transform || heightHandle.parent != transform || depthHandle.parent != transform)
        {
            Debug.LogError("Check the three distinct direct-child handles and positive Estimate limits.", this);
            return;
        }
        estimate = target;
        useLargeFrontLayout = !small && !isCylinder;
        largeHandleClearance = 0f;
        for (int i = 0; i < handles.Length; i++)
        {
            handles[i].localScale = small ? originalRootScale[i] : originalRootScale[i] * largeHandleScaleMultiplier;
            if (visuals[i].hint)
                visuals[i].hint.text = i == 1 ? "Drag Up / Down" : i == 2 ? "Drag Front / Back"
                    : cylinder ? "Drag In / Out" : "Drag Left / Right";
            // Handle_Base's centred collider is 1.5 local units wide; also allow for the pulsing shell.
            Vector3 scale = handles[i].lossyScale;
            float largestAxis = Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            largeHandleClearance = Mathf.Max(largeHandleClearance, largestAxis * 1.5f);
        }
        bottomY = estimate.bounds.min.y;
        applyInitialLimits = true;
    }

    public void Unbind()
    {
        estimate = null;
        EndDrag();
        if (handles == null) return;
        foreach (var handle in handles)
            if (handle && handle.parent == transform) handle.gameObject.SetActive(false);
    }

    private void OnEnable()
    {
        if (!rightRemote) return;
        xrInteractor = rightRemote.GetComponentInChildren<RaycastInteractor>(true);
        rightRemote.OnPress.AddListener(OnRemotePress);
        rightRemote.OnRelease.AddListener(OnRemoteRelease);
    }

    private void OnDisable()
    {
        if (rightRemote)
        {
            rightRemote.OnPress.RemoveListener(OnRemotePress);
            rightRemote.OnRelease.RemoveListener(OnRemoteRelease);
        }
        EndDrag();
        if (handles != null)
            foreach (var handle in handles)
                if (handle && handle.parent == transform) handle.gameObject.SetActive(false);
    }

    private void EndDrag() => dragSource = DragSource.None;
    private void OnApplicationFocus(bool focused) { if (!focused) EndDrag(); }
    private void OnApplicationPause(bool paused) { if (paused) EndDrag(); }

    private bool RemoteAvailable()
    {
        if (!xrCamera || !xrCamera.isActiveAndEnabled || !rightRemote || !rightRemote.isActiveAndEnabled ||
            !xrInteractor || !xrInteractor.isActiveAndEnabled || !xrInteractor.rayPointer ||
            !xrInteractor.rayPointer.gameObject.activeInHierarchy || xrInteractor.rayLength <= 0f) return false;

        var device = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        return device.isValid && device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.trigger, out _) &&
            (!device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.isTracked, out bool tracked) || tracked);
    }

    private Ray RemoteRay()
    {
        Transform pointer = xrInteractor.rayPointer;
        return new Ray(pointer.position, pointer.forward);
    }

    private void OnRemotePress()
    {
        if (!estimate || !XRSettings.isDeviceActive || !RemoteAvailable()) return;
        TryBeginDrag(DragSource.RightRemote, RemoteRay(), xrCamera, xrInteractor.rayLength, xrInteractor.layerMask);
    }

    private void OnRemoteRelease()
    {
        if (dragSource == DragSource.RightRemote) EndDrag();
    }

    // EZPZ dispatches press/release in Update. Apply motion only after those events.
    private void LateUpdate()
    {
        if (!estimate) return;
        var mouse = Mouse.current;
        bool xrMode = XRSettings.isDeviceActive;
        bool useMouse = !xrMode && webCamera && webCamera.isActiveAndEnabled && mouse != null;
        bool useRemote = xrMode && RemoteAvailable();
        bool available = useMouse || useRemote;
        Bounds mesh = estimate.localBounds;
        if (available && applyInitialLimits)
        {
            Vector3 initial = estimate.transform.localScale;
            for (int axis = 0; axis < 3; axis++)
            {
                float cmPerUnit = 100f * mesh.size[axis];
                initial[axis] = Mathf.Clamp(initial[axis], limits.minCm[axis] / cmPerUnit, limits.maxCm[axis] / cmPerUnit);
            }
            if (isCylinder) initial.z = initial.x * mesh.size.x / mesh.size.z;
            estimate.transform.localScale = initial;
            estimate.transform.position += Vector3.up * (bottomY - estimate.bounds.min.y);
            applyInitialLimits = false;
        }
        for (int i = 0; i < handles.Length; i++)
        {
            Transform handle = handles[i];
            bool visible = available && (!isCylinder || i != 2);
            if (handle.gameObject.activeSelf != visible) handle.gameObject.SetActive(visible);
            if (available && !useLargeFrontLayout && !isCylinder)
            {
                Vector3 fraction = layout[i] - Vector3.up * 0.5f;
                handle.position = estimate.transform.TransformPoint(mesh.center + Vector3.Scale(fraction, mesh.size));
            }
        }
        if (!available)
        {
            EndDrag();
            return;
        }
        Ray pointer = useRemote ? RemoteRay() : webCamera.ScreenPointToRay(mouse.position.ReadValue());
        PositionFixedHandles(mesh);
        UpdateInteraction(mouse, useMouse, useRemote, mesh, pointer);
        if (dragSource != DragSource.None) PositionFixedHandles(mesh);
        int hoverAxis = -1;
        if (dragSource == DragSource.None)
        {
            float reach = useRemote ? xrInteractor.rayLength : Mathf.Infinity;
            int mask = useRemote ? xrInteractor.layerMask.value : Physics.DefaultRaycastLayers;
            hoverAxis = HitAxis(pointer, reach, mask, out _);
        }
        UpdateVisuals(hoverAxis);
    }

    private void PositionFixedHandles(Bounds mesh)
    {
        if (!isCylinder && !useLargeFrontLayout) return;
        Transform frame = estimate.transform;
        float clearance = largeHandleClearance + 0.035f;
        Vector3 sideCentre = mesh.center;
        sideCentre.x = mesh.max.x;
        Vector3 frontCentre = mesh.center;
        frontCentre.z = mesh.max.z;
        Vector3 edge = new Vector3(mesh.max.x, Mathf.Lerp(mesh.min.y, mesh.max.y, 0.9f), mesh.max.z);

        if (useLargeCylinderLayout)
        {
            // In the starting view local +Z is screen-right, and local +X faces the player.
            widthHandle.position = frame.TransformPoint(frontCentre) + frame.forward * clearance;
            sideCentre.y = edge.y;
            heightHandle.position = frame.TransformPoint(sideCentre) + frame.right * clearance;
            return;
        }

        // Large Box: the corrected 90-degree spawn orientation makes local -X
        // the player's right-hand side. Keep Cylinder positioning unchanged.
        if (useLargeFrontLayout)
            sideCentre.x = mesh.min.x;

        widthHandle.position = frame.TransformPoint(sideCentre) +
            (useLargeFrontLayout ? -frame.right : frame.right) * clearance;
        if (isCylinder)
        {
            frontCentre.y = mesh.max.y;
            heightHandle.position = frame.TransformPoint(frontCentre) + frame.forward * clearance + frame.up * 0.02f;
            return;
        }
        depthHandle.position = frame.TransformPoint(frontCentre) + frame.forward * clearance;
        // Large Box: put the Height Handle at the upper-right (-X/+Z)
        // corner, slightly above the top surface.
        if (useLargeFrontLayout)
            edge.x = mesh.min.x;
        edge.y = mesh.max.y;
        heightHandle.position = frame.TransformPoint(edge) +
            ((useLargeFrontLayout ? -frame.right : frame.right) + frame.forward) * clearance +
            frame.up * 0.03f;
    }

    private void UpdateVisuals(int hoverAxis)
    {
        for (int i = 0; i < visuals.Length; i++)
        {
            HandleVisual visual = visuals[i];
            if (!visual.renderer) continue;
            bool grabbed = dragSource != DragSource.None && dragAxis == i;
            Material material = grabbed ? grabbedMaterial : i == hoverAxis ? hoverMaterial : visual.normalMaterial;
            if (!material) material = visual.normalMaterial;
            if (visual.renderer.sharedMaterial != material) visual.renderer.sharedMaterial = material;
            Vector3 scale = grabbed ? visual.normalScale * 1.12f : visual.normalScale;
            if (visual.renderer.transform.localScale != scale) visual.renderer.transform.localScale = scale;
            if (visual.hint)
            {
                Transform label = visual.hint.transform.parent;
                bool showHint = !HasGrabbedHandle && i == hoverAxis;
                if (label.gameObject.activeSelf != showHint) label.gameObject.SetActive(showHint);
                if (showHint)
                {
                    Camera view = XRSettings.isDeviceActive ? xrCamera : webCamera;
                    Vector3 eye = view.transform.position;
                    Vector3 position = handles[i].position + view.transform.up * (largeHandleClearance + 0.025f);
                    // The +Z handle can be picked through the estimate. Keep its text on the visible side too.
                    Ray sightline = new Ray(eye, (position - eye).normalized);
                    if (estimate.bounds.IntersectRay(sightline, out float entry) && entry > 0f)
                        position = sightline.GetPoint(Mathf.Min(Vector3.Distance(position, eye), Mathf.Max(0f, entry - 0.04f)));
                    label.position = position;
                    visual.hint.transform.rotation = view.transform.rotation;
                }
            }
            bool guide = !HasGrabbedHandle && !grabbed && i != hoverAxis;
            if (visual.attention && visual.attention.activeSelf != guide) visual.attention.SetActive(guide);
        }
    }

    private void UpdateInteraction(Mouse mouse, bool useMouse, bool useRemote, Bounds mesh, Ray pointer)
    {
        if (dragSource == DragSource.RightRemote)
        {
            if (!useRemote || !rightRemote.pressOnceFlag) EndDrag();
            else UpdateDrag(pointer, mesh);
            return;
        }
        if (!useMouse || !mouse.leftButton.isPressed)
        {
            EndDrag();
            return;
        }

        if (mouse.leftButton.wasPressedThisFrame)
            TryBeginDrag(DragSource.Mouse, pointer, webCamera, Mathf.Infinity, Physics.DefaultRaycastLayers);
        else if (dragSource == DragSource.Mouse)
            UpdateDrag(pointer, mesh);
    }

    private void TryBeginDrag(DragSource source, Ray ray, Camera view, float reach, int mask)
    {
        if (dragSource != DragSource.None) return;
        int axis = HitAxis(ray, reach, mask, out var hit);
        if (axis < 0) return;
        dragSource = source;
        BeginDrag(axis, hit.point, view, ray);
        HasGrabbedHandle = true;
    }

    // Only the Large Box can hide its fixed +Z handle from a front-oblique view.
    private readonly RaycastHit[] depthPickHits = new RaycastHit[16];

    private int HitAxis(Ray ray, float reach, int mask, out RaycastHit hit)
    {
        Physics.SyncTransforms();
        if (!Physics.Raycast(ray, out hit, reach, mask)) return -1;
        for (int i = 0; i < handles.Length; i++)
            if (hit.collider.transform.IsChildOf(handles[i])) return i;
        if (!useLargeFrontLayout || hit.collider.transform != estimate.transform) return -1;

        // Ignore only the bound Estimate when resolving the next collider on this ray.
        int count = Physics.RaycastNonAlloc(ray, depthPickHits, reach, mask);
        var hits = count == depthPickHits.Length ? Physics.RaycastAll(ray, reach, mask) : depthPickHits;
        if (hits != depthPickHits) count = hits.Length;
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            RaycastHit candidate = hits[i];
            if (candidate.collider.transform == estimate.transform || candidate.distance >= nearest) continue;
            nearest = candidate.distance;
            hit = candidate;
        }
        if (hit.collider.transform.IsChildOf(depthHandle)) return 2;
        return -1;
    }

    private bool TryGetDragDelta(Ray ray, out float delta)
    {
        delta = 0f;
        if (isCylinder && dragSource == DragSource.Mouse)
        {
            cylinderMouseMetres += Vector2.Dot(Mouse.current.delta.ReadValue(), cylinderScreenDirection) * metresPerPixel;
            delta = cylinderMouseMetres;
            return true;
        }
        if (useLargeFrontLayout && dragAxis == 2 && dragSource == DragSource.Mouse)
        {
            // The Web rig locks the cursor and also uses mouse motion to turn the camera.
            depthMouseTravel += Mouse.current.delta.ReadValue();
            if (mouseDepthGesture == MouseDepthGesture.Undecided)
            {
                if (depthMouseTravel.sqrMagnitude < 4f) return false;
                mouseDepthGesture = Mathf.Abs(depthMouseTravel.y) > Mathf.Abs(depthMouseTravel.x)
                    ? MouseDepthGesture.PullPush : MouseDepthGesture.AlongFace;
            }
            if (mouseDepthGesture == MouseDepthGesture.PullPush)
            {
                delta = -depthMouseTravel.y * metresPerPixel;
                return true;
            }
        }
        if (!dragPlane.Raycast(ray, out float distance)) return false;
        delta = Vector3.Dot(ray.GetPoint(distance) - pressPoint, dragDirection);
        return true;
    }

    private void UpdateDrag(Ray ray, Bounds mesh)
    {
        if (!TryGetDragDelta(ray, out float delta)) return;
        float metres = Mathf.Clamp(startSize + delta, limits.minCm[dragAxis] / 100f, limits.maxCm[dragAxis] / 100f);
        Vector3 scale = estimate.transform.localScale;
        scale[dragAxis] = metres / mesh.size[dragAxis];
        if (isCylinder && dragAxis == 0) scale.z = metres / mesh.size.z;
        estimate.transform.localScale = scale;
        estimate.transform.position += Vector3.up * (bottomY - estimate.bounds.min.y);
    }

    private void BeginDrag(int axis, Vector3 hitPoint, Camera view, Ray pressRay)
    {
        dragAxis = axis;
        pressPoint = hitPoint;
        startSize = estimate.localBounds.size[axis] * estimate.transform.localScale[axis];
        if (isCylinder || (useLargeFrontLayout && axis == 2))
        {
            if (dragSource == DragSource.Mouse)
            {
                depthMouseTravel = Vector2.zero;
                mouseDepthGesture = MouseDepthGesture.Undecided;
                Vector3 pixel = view.WorldToScreenPoint(hitPoint);
                metresPerPixel = Vector3.Distance(view.ScreenToWorldPoint(pixel + Vector3.up),
                    view.ScreenToWorldPoint(pixel));
            }
            // At an off-centre hit the sightline is the pointer ray, not the camera forward axis.
            Vector3 sightline = pressRay.direction.normalized;
            dragPlane = new Plane(sightline, hitPoint);
            Vector3 axisWorld = isCylinder
                ? (axis == 0 ? estimate.transform.right : estimate.transform.up)
                : estimate.transform.forward;
            Vector3 outward = Vector3.ProjectOnPlane(axisWorld, sightline);
            // End-on fallback: pull down for a horizontal dimension, drag up for height.
            dragDirection = outward.sqrMagnitude >= 0.04f ? outward.normalized
                : Vector3.ProjectOnPlane(axis == 1 ? view.transform.up : -view.transform.up, sightline).normalized;
            if (isCylinder && dragSource == DragSource.Mouse)
            {
                // Freeze the screen direction at press; the Web camera also consumes mouse motion.
                Vector2 pixel = view.WorldToScreenPoint(hitPoint);
                Vector2 alongAxis = view.WorldToScreenPoint(hitPoint + dragDirection * 0.01f);
                cylinderScreenDirection = (alongAxis - pixel).normalized;
                cylinderMouseMetres = 0f;
            }
            return;
        }
        Vector3 normal = view.transform.forward;
        dragPlane = new Plane(normal, hitPoint);
        Vector3 localAxis = Vector3.zero;
        float side = layout[axis][axis] - (axis == 1 ? 0.5f : 0f);
        localAxis[axis] = side < 0f ? -1f : 1f;
        // The Large Box Width Handle was moved to local -X. Use that
        // outward direction for drag, without changing Depth or Height.
        if (useLargeFrontLayout && axis == 0)
            localAxis.x = -1f;
        Vector3 projected = Vector3.ProjectOnPlane(estimate.transform.TransformDirection(localAxis), normal);
        // A camera-facing depth axis has no stable screen projection. Drag up to enlarge it.
        dragDirection = projected.sqrMagnitude < 0.04f ? view.transform.up : projected.normalized;
    }
}

