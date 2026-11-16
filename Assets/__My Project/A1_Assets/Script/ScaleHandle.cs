using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

public class ScaleHandle : MonoBehaviour
{
    [Header("References")]
    public Camera playerCamera;
    public Transform targetObject;

    public GameObject hintLabel;
    public GameObject glowShell;
    public Renderer handleRenderer;


    [Header("Input")]
    public bool enableMouseInput = true;


    [Header("XR Controller Input")]
    public bool enableXRInput = false;

    [Tooltip("Drag Right Controller > EZPZ XR Remote - R > Laser Pointer here.")]
    public Transform xrRayOrigin;

    public float xrRayDistance = 20f;
    public LayerMask xrRaycastMask = ~0;

    [Tooltip("Trigger threshold used for XR interaction.")]
    public float xrTriggerThreshold = 0.1f;


    [Header("First Drag Complete")]
    public GameObject showAfterFirstDrag;
    public bool showOnlyOnce = true;


    [Header("Materials")]
    public Material normalMaterial;
    public Material hoverMaterial;
    public Material grabbedMaterial;


    [Header("Handle Movement Axes")]
    public bool moveX = false;
    public bool moveY = true;
    public bool moveZ = true;


    [Header("Object Scale Axes")]
    public bool scaleX = true;
    public bool scaleY = true;
    public bool scaleZ = true;


    [Header("Position Lock")]
    public bool keepBottomFixed = true;


    [Header("Handle Follow")]
    public bool followTargetEdge = true;


    [Header("Scale Range")]
    public float maxScaleMultiplier = 5f;

    [Tooltip("How far the pointer needs to drag to reach maximum scale.")]
    public float maxDragDistance = 0.8f;


    [Header("Grab Feedback")]
    public float grabbedScaleMultiplier = 1.12f;


    // -------------------------------------------------------
    // PRIVATE VARIABLES
    // -------------------------------------------------------

    private enum DragSource
    {
        None,
        Mouse,
        XR
    }

    private DragSource dragSource = DragSource.None;

    private bool dragging = false;

    private bool mouseHovering = false;
    private bool xrHovering = false;

    private bool hasDragged = false;
    private bool firstDragActionTriggered = false;

    private Plane dragPlane;

    private Vector3 startHandlePosition;
    private Vector3 startObjectScale;
    private Vector3 startObjectPosition;

    private Vector3 originalVisualScale;

    private Vector3 dragDirection;

    private float fixedBottomY;

    private float handleXOffset;
    private float handleYOffset;
    private float handleZOffset;

    private bool usePositiveX;
    private bool usePositiveY;
    private bool usePositiveZ;

    private UnityEngine.XR.InputDevice rightController;

    private bool previousXRTriggerPressed = false;


    // -------------------------------------------------------
    // START
    // -------------------------------------------------------

    void Start()
    {
        SaveInitialState();
        BuildDragDirection();

        if (hintLabel != null)
            hintLabel.SetActive(false);

        if (showAfterFirstDrag != null)
            showAfterFirstDrag.SetActive(false);

        SetNormalVisual();

        FindRightController();
    }


    // -------------------------------------------------------
    // UPDATE
    // -------------------------------------------------------

    void Update()
    {
        mouseHovering = false;
        xrHovering = false;


        // ---------------------------------------------------
        // XR TRIGGER STATE
        // ---------------------------------------------------

        bool xrTriggerPressed = false;
        bool xrTriggerPressedThisFrame = false;
        bool xrTriggerReleasedThisFrame = false;

        if (enableXRInput)
        {
            xrTriggerPressed = GetXRTriggerPressed();

            xrTriggerPressedThisFrame =
                xrTriggerPressed &&
                !previousXRTriggerPressed;

            xrTriggerReleasedThisFrame =
                !xrTriggerPressed &&
                previousXRTriggerPressed;
        }


        // ---------------------------------------------------
        // BUILD RAYS
        // ---------------------------------------------------

        Ray mouseRay = new Ray();
        Ray xrRay = new Ray();

        bool hasMouseRay = false;
        bool hasXRRay = false;


        // ---------------------------------------------------
        // MOUSE RAY
        // ---------------------------------------------------

        if (enableMouseInput &&
            Mouse.current != null &&
            playerCamera != null)
        {
            Vector2 mousePosition =
                Mouse.current.position.ReadValue();

            mouseRay =
                playerCamera.ScreenPointToRay(mousePosition);

            hasMouseRay = true;

            if (!dragging)
            {
                mouseHovering =
                    IsRayHoveringHandle(
                        mouseRay,
                        Mathf.Infinity,
                        ~0
                    );
            }
        }


        // ---------------------------------------------------
        // XR RAY
        // ---------------------------------------------------

        if (enableXRInput &&
            xrRayOrigin != null)
        {
            xrRay =
                new Ray(
                    xrRayOrigin.position,
                    xrRayOrigin.forward
                );

            hasXRRay = true;

            if (!dragging)
            {
                xrHovering =
                    IsRayHoveringHandle(
                        xrRay,
                        xrRayDistance,
                        xrRaycastMask
                    );
            }
        }


        // ---------------------------------------------------
        // START DRAG
        // ---------------------------------------------------

        if (!dragging)
        {
            // Mouse
            if (mouseHovering &&
                hasMouseRay &&
                Mouse.current != null &&
                Mouse.current.leftButton.wasPressedThisFrame)
            {
                BeginDrag(
                    DragSource.Mouse,
                    mouseRay
                );
            }

            // XR
            else if (xrHovering &&
                     hasXRRay &&
                     xrTriggerPressedThisFrame)
            {
                BeginDrag(
                    DragSource.XR,
                    xrRay
                );
            }
        }


        // ---------------------------------------------------
        // MOUSE DRAGGING
        // ---------------------------------------------------

        if (dragging &&
            dragSource == DragSource.Mouse &&
            hasMouseRay &&
            Mouse.current != null)
        {
            if (Mouse.current.leftButton.isPressed)
            {
                UpdateDrag(mouseRay);
            }

            if (Mouse.current.leftButton.wasReleasedThisFrame)
            {
                EndDrag();
            }
        }


        // ---------------------------------------------------
        // XR DRAGGING
        // ---------------------------------------------------

        if (dragging &&
            dragSource == DragSource.XR &&
            hasXRRay)
        {
            if (xrTriggerPressed)
            {
                UpdateDrag(xrRay);
            }

            if (xrTriggerReleasedThisFrame)
            {
                EndDrag();
            }
        }


        // ---------------------------------------------------
        // VISUAL FEEDBACK
        // ---------------------------------------------------

        if (dragging)
        {
            SetGrabbedVisual();
        }
        else if (mouseHovering || xrHovering)
        {
            SetHoverVisual();
        }
        else
        {
            SetNormalVisual();
        }


        previousXRTriggerPressed =
            xrTriggerPressed;
    }


    // -------------------------------------------------------
    // XR INPUT
    // -------------------------------------------------------

    void FindRightController()
    {
        rightController =
            UnityEngine.XR.InputDevices.GetDeviceAtXRNode(
                UnityEngine.XR.XRNode.RightHand
            );
    }


    bool GetXRTriggerPressed()
    {
        if (!rightController.isValid)
        {
            FindRightController();
        }

        if (!rightController.isValid)
            return false;


        // Try digital trigger button first
        if (rightController.TryGetFeatureValue(
            UnityEngine.XR.CommonUsages.triggerButton,
            out bool triggerButtonPressed))
        {
            if (triggerButtonPressed)
                return true;
        }


        // Fallback to analogue trigger value
        if (rightController.TryGetFeatureValue(
            UnityEngine.XR.CommonUsages.trigger,
            out float triggerValue))
        {
            return triggerValue >= xrTriggerThreshold;
        }


        return false;
    }


    // -------------------------------------------------------
    // RAY HOVER
    // -------------------------------------------------------

    bool IsRayHoveringHandle(
        Ray ray,
        float distance,
        LayerMask layerMask)
    {
        if (Physics.Raycast(
            ray,
            out RaycastHit hit,
            distance,
            layerMask))
        {
            if (hit.transform == transform ||
                hit.transform.IsChildOf(transform))
            {
                return true;
            }
        }

        return false;
    }


    // -------------------------------------------------------
    // DRAG START
    // -------------------------------------------------------

    void BeginDrag(
        DragSource source,
        Ray pointerRay)
    {
        dragging = true;
        dragSource = source;
        hasDragged = true;

        Vector3 planeNormal;

        if (playerCamera != null)
        {
            planeNormal =
                playerCamera.transform.forward;
        }
        else
        {
            planeNormal =
                -pointerRay.direction;
        }

        dragPlane =
            new Plane(
                planeNormal,
                transform.position
            );
    }


    // -------------------------------------------------------
    // DRAG UPDATE
    // -------------------------------------------------------

    void UpdateDrag(Ray pointerRay)
    {
        if (dragPlane.Raycast(
            pointerRay,
            out float enter))
        {
            Vector3 pointerPosition =
                pointerRay.GetPoint(enter);

            Vector3 fromStart =
                pointerPosition -
                startHandlePosition;

            float dragDistance =
                Vector3.Dot(
                    fromStart,
                    dragDirection
                );

            dragDistance =
                Mathf.Clamp(
                    dragDistance,
                    0f,
                    maxDragDistance
                );

            ResizeTarget(dragDistance);
        }
    }


    // -------------------------------------------------------
    // DRAG END
    // -------------------------------------------------------

    void EndDrag()
    {
        dragging = false;
        dragSource = DragSource.None;

        if (showAfterFirstDrag != null)
        {
            if (!showOnlyOnce ||
                !firstDragActionTriggered)
            {
                showAfterFirstDrag.SetActive(true);

                firstDragActionTriggered = true;
            }
        }
    }


    // -------------------------------------------------------
    // SAVE INITIAL STATE
    // -------------------------------------------------------

    void SaveInitialState()
    {
        startHandlePosition =
            transform.position;

        if (targetObject != null)
        {
            startObjectScale =
                targetObject.localScale;

            startObjectPosition =
                targetObject.position;

            Bounds bounds =
                GetTargetBounds();

            if (keepBottomFixed)
            {
                fixedBottomY =
                    bounds.min.y;
            }

            if (followTargetEdge)
            {
                usePositiveX =
                    transform.position.x >=
                    bounds.center.x;

                usePositiveY =
                    transform.position.y >=
                    bounds.center.y;

                usePositiveZ =
                    transform.position.z >=
                    bounds.center.z;

                float edgeX =
                    usePositiveX
                        ? bounds.max.x
                        : bounds.min.x;

                float edgeY =
                    usePositiveY
                        ? bounds.max.y
                        : bounds.min.y;

                float edgeZ =
                    usePositiveZ
                        ? bounds.max.z
                        : bounds.min.z;

                handleXOffset =
                    transform.position.x -
                    edgeX;

                handleYOffset =
                    transform.position.y -
                    edgeY;

                handleZOffset =
                    transform.position.z -
                    edgeZ;
            }
        }

        if (handleRenderer != null)
        {
            originalVisualScale =
                handleRenderer
                .transform
                .localScale;
        }
    }


    // -------------------------------------------------------
    // DRAG DIRECTION
    // -------------------------------------------------------

    void BuildDragDirection()
    {
        Vector3 direction =
            Vector3.zero;

        if (moveX)
            direction += Vector3.right;

        if (moveY)
            direction += Vector3.up;

        if (moveZ)
            direction += Vector3.forward;

        if (direction == Vector3.zero)
        {
            direction =
                Vector3.up;
        }

        dragDirection =
            direction.normalized;
    }


    // -------------------------------------------------------
    // RESIZE TARGET
    // -------------------------------------------------------

    void ResizeTarget(float dragDistance)
    {
        if (targetObject == null)
            return;

        float t =
            Mathf.Clamp01(
                dragDistance /
                maxDragDistance
            );

        float multiplier =
            Mathf.Lerp(
                1f,
                maxScaleMultiplier,
                t
            );

        // Keep other handle changes
        Vector3 newScale =
            targetObject.localScale;

        if (scaleX)
        {
            newScale.x =
                startObjectScale.x *
                multiplier;
        }

        if (scaleY)
        {
            newScale.y =
                startObjectScale.y *
                multiplier;
        }

        if (scaleZ)
        {
            newScale.z =
                startObjectScale.z *
                multiplier;
        }

        targetObject.localScale =
            newScale;


        // Keep bottom fixed
        if (keepBottomFixed)
        {
            Bounds newBounds =
                GetTargetBounds();

            float bottomDifference =
                fixedBottomY -
                newBounds.min.y;

            targetObject.position +=
                Vector3.up *
                bottomDifference;
        }

        UpdateHandlePosition();
    }


    // -------------------------------------------------------
    // HANDLE FOLLOW TARGET EDGE
    // -------------------------------------------------------

    void UpdateHandlePosition()
    {
        if (!followTargetEdge ||
            targetObject == null)
            return;

        Bounds bounds =
            GetTargetBounds();

        float edgeX =
            usePositiveX
                ? bounds.max.x
                : bounds.min.x;

        float edgeY =
            usePositiveY
                ? bounds.max.y
                : bounds.min.y;

        float edgeZ =
            usePositiveZ
                ? bounds.max.z
                : bounds.min.z;

        Vector3 newPosition =
            transform.position;

        if (moveX)
        {
            newPosition.x =
                edgeX +
                handleXOffset;
        }

        if (moveY)
        {
            newPosition.y =
                edgeY +
                handleYOffset;
        }

        if (moveZ)
        {
            newPosition.z =
                edgeZ +
                handleZOffset;
        }

        transform.position =
            newPosition;
    }


    // -------------------------------------------------------
    // TARGET BOUNDS
    // -------------------------------------------------------

    Bounds GetTargetBounds()
    {
        Renderer[] renderers =
            targetObject
            .GetComponentsInChildren<Renderer>(true);

        if (renderers.Length == 0)
        {
            return new Bounds(
                targetObject.position,
                Vector3.zero
            );
        }

        Bounds bounds =
            renderers[0].bounds;

        for (int i = 1;
             i < renderers.Length;
             i++)
        {
            bounds.Encapsulate(
                renderers[i].bounds
            );
        }

        return bounds;
    }


    // -------------------------------------------------------
    // RESET
    // -------------------------------------------------------

    public void ResetInteraction()
    {
        dragging = false;
        dragSource = DragSource.None;

        mouseHovering = false;
        xrHovering = false;

        hasDragged = false;
        firstDragActionTriggered = false;

        previousXRTriggerPressed = false;

        if (targetObject != null)
        {
            targetObject.localScale =
                startObjectScale;

            targetObject.position =
                startObjectPosition;
        }

        transform.position =
            startHandlePosition;

        if (showAfterFirstDrag != null)
        {
            showAfterFirstDrag.SetActive(false);
        }

        if (hintLabel != null)
        {
            hintLabel.SetActive(false);
        }

        SetNormalVisual();
    }


    // -------------------------------------------------------
    // NORMAL VISUAL
    // -------------------------------------------------------

    void SetNormalVisual()
    {
        if (handleRenderer != null &&
            normalMaterial != null)
        {
            handleRenderer.sharedMaterial =
                normalMaterial;
        }

        if (hintLabel != null)
            hintLabel.SetActive(false);

        if (handleRenderer != null)
        {
            handleRenderer
                .transform
                .localScale =
                originalVisualScale;
        }

        if (glowShell != null)
        {
            glowShell.SetActive(
                !hasDragged
            );
        }
    }


    // -------------------------------------------------------
    // HOVER VISUAL
    // -------------------------------------------------------

    void SetHoverVisual()
    {
        if (handleRenderer != null &&
            hoverMaterial != null)
        {
            handleRenderer.sharedMaterial =
                hoverMaterial;
        }

        if (hintLabel != null)
            hintLabel.SetActive(true);

        if (handleRenderer != null)
        {
            handleRenderer
                .transform
                .localScale =
                originalVisualScale;
        }

        if (glowShell != null)
            glowShell.SetActive(false);
    }


    // -------------------------------------------------------
    // GRABBED VISUAL
    // -------------------------------------------------------

    void SetGrabbedVisual()
    {
        if (handleRenderer != null &&
            grabbedMaterial != null)
        {
            handleRenderer.sharedMaterial =
                grabbedMaterial;
        }

        if (hintLabel != null)
            hintLabel.SetActive(true);

        if (handleRenderer != null)
        {
            handleRenderer
                .transform
                .localScale =
                originalVisualScale *
                grabbedScaleMultiplier;
        }

        if (glowShell != null)
            glowShell.SetActive(false);
    }
}