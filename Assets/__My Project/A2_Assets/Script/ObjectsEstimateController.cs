   
using TMPro;
using UnityEngine;

public sealed class ObjectsEstimateController : MonoBehaviour
{
    [SerializeField] private ObjectsSession session;
    [SerializeField] private MeshRenderer boxTemplate;
    [SerializeField] private MeshRenderer cylinderTemplate;

    [System.Serializable]
    private struct BoxSize
    {
        [Min(0.01f)] public float width, height, depth;
    }

    [System.Serializable]
    private struct CylinderSize
    {
        [Min(0.01f)] public float diameter, height;
    }

    [Header("Initial Estimate Sizes (cm)")]
    [SerializeField] private BoxSize smallBox =
        new BoxSize { width = 15, height = 15, depth = 15 };

    [SerializeField] private BoxSize largeBox =
        new BoxSize { width = 80, height = 80, depth = 80 };

    [SerializeField] private CylinderSize smallCylinder =
        new CylinderSize { diameter = 12, height = 20 };

    [SerializeField] private CylinderSize largeCylinder =
        new CylinderSize { diameter = 50, height = 70 };

    [SerializeField] private WebBoxResizeHandles webBoxHandles;

    [Header("Existing A2 comparison UI")]
    [SerializeField] private SelectionManager comparison;
    [SerializeField] private Material estimateOverlay, actualOverlay, actualSolid;

    [System.Serializable]
    private class InteractionUI
    {
        public GameObject lockButton, measurementDisplay;
        public TMP_Text titleText, valueText, dimensionText;

        public void HideEstimateControls()
        {
            lockButton.SetActive(false);
            measurementDisplay.SetActive(false);
        }
    }

    [SerializeField] private InteractionUI smallUI, largeUI;
    private InteractionUI ui;

    private MeshRenderer estimate;
    private Transform placementZone;
    private PulseGlow placementPulse;

    private MeshRenderer actual, transparentEstimate, transparentActual;

    public Vector3 LockedEstimateCm { get; private set; }
    private bool locked;

    private Vector3 EstimateCm =>
        Vector3.Scale(
            estimate.localBounds.size,
            estimate.transform.localScale
        ) * 100f;

    private bool IsBox =>
        session.SelectedShape == ObjectsSession.Shape.Box;

    private string DimensionOrder =>
        IsBox ? "Width × Depth × Height" : "Diameter × Height";

    private string Measurements(Vector3 cm) => IsBox
        ? $"{cm.x:0.#} × {cm.z:0.#} × {cm.y:0.#}"
        : $"{cm.x:0.#} × {cm.y:0.#}";

    public void LockEstimate()
    {
        if (!estimate || locked) return;

        LockedEstimateCm = EstimateCm;
        locked = true;

        if (webBoxHandles)
            webBoxHandles.Unbind();
    }

    public void RevealActual()
    {
        if (!locked || actual) return;

        // Align both objects on the same support plane.
        actual = ComparisonCopy("Actual", actualSolid);

        Vector3 mesh = actual.localBounds.size;
        Vector3 metres = (Vector3)session.ActualCm / 100f;

        actual.transform.localScale = new Vector3(
            metres.x / mesh.x,
            metres.y / mesh.y,
            metres.z / mesh.z
        );

        Bounds a = actual.bounds;
        Bounds e = estimate.bounds;

        actual.transform.position += new Vector3(
            e.center.x - a.center.x,
            e.min.y - a.min.y,
            e.center.z - a.center.z
        );

        transparentEstimate = ComparisonCopy(
            "Estimate overlay",
            estimateOverlay
        );

        transparentActual = ComparisonCopy(
            "Actual overlay",
            actualOverlay
        );

        transparentActual.transform.SetPositionAndRotation(
            actual.transform.position,
            actual.transform.rotation
        );

        transparentActual.transform.localScale =
            actual.transform.localScale;

        comparison.estimateObject = estimate.transform;

        comparison.estimateTransparentObject =
            transparentEstimate.transform;

        comparison.actualObjects =
            new[] { actual.gameObject };

        comparison.actualTransparentObjects =
            new[] { transparentActual.gameObject };

        comparison.SelectOption(0);
        comparison.RevealSelected();

        ui.titleText.text = DimensionOrder + " (cm)";

        ui.valueText.text =
            "Estimate (gold)  " + Measurements(LockedEstimateCm);

        ui.dimensionText.text =
            "Actual (green)  " + Measurements(session.ActualCm);
    }

    private MeshRenderer ComparisonCopy(
        string label,
        Material material
    )
    {
        MeshRenderer copy = Instantiate(
            estimate,
            estimate.transform.position,
            estimate.transform.rotation
        );

        copy.name =
            $"{label} - {session.SelectedCategory} {session.SelectedShape}";

        copy.sharedMaterial = material;

        foreach (Collider c in copy.GetComponentsInChildren<Collider>())
        {
            c.enabled = false;
        }

        return copy;
    }

    public void FinishComparison()
    {
        if (placementZone)
            placementZone.gameObject.SetActive(false);

        if (comparison)
            comparison.HideAllActualObjects();

        if (estimate)
            estimate.gameObject.SetActive(false);

        if (transparentEstimate)
            transparentEstimate.gameObject.SetActive(false);
    }

    private static void Discard(ref MeshRenderer model)
    {
        if (!model) return;

        model.gameObject.SetActive(false);
        Destroy(model.gameObject);
        model = null;
    }

    private void Awake()
    {
        smallUI.HideEstimateControls();
        largeUI.HideEstimateControls();

        if (session && webBoxHandles)
        {
            session.DimensionsConfirmed +=
                webBoxHandles.BeginEstimateGuidance;
        }
    }

    private void OnDestroy()
    {
        if (session && webBoxHandles)
        {
            session.DimensionsConfirmed -=
                webBoxHandles.BeginEstimateGuidance;
        }
    }

    private void OnEnable()
    {
        if (session == null)
        {
            Debug.LogWarning(
                "Assign the A2 ObjectsSession to the estimate controller.",
                this
            );
            return;
        }

        session.DimensionsConfirmed += ShowEstimate;
        session.SelectionChanged += RemoveEstimate;

        if (session.Confirmed)
            ShowEstimate();
    }

    private void OnDisable()
    {
        if (session != null)
        {
            session.DimensionsConfirmed -= ShowEstimate;
            session.SelectionChanged -= RemoveEstimate;
        }

        RemoveEstimate();
    }

    private void ShowEstimate()
    {
        if (estimate != null || !session.Confirmed)
            return;

        bool box =
            session.SelectedShape == ObjectsSession.Shape.Box;

        MeshRenderer template =
            box ? boxTemplate : cylinderTemplate;

        Transform anchor = session.DisplayAnchor;

        if (template == null || anchor == null)
        {
            Debug.LogError(
                "Assign the estimate template and the selected display anchor.",
                this
            );
            return;
        }

        // Find the floor or tabletop surface.
        const float probeMargin = 0.15f;

        Vector3 centre = anchor.position;

        if (!Physics.Raycast(
            centre + Vector3.up * probeMargin,
            Vector3.down,
            out RaycastHit surface,
            2f * probeMargin,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore
        ))
        {
            Debug.LogError(
                $"No display surface within {probeMargin} m of {anchor.name}.",
                anchor
            );
            return;
        }

        bool small =
            session.SelectedCategory == ObjectsSession.Category.Small;

        Vector3 sizeCm;

        if (box)
        {
            BoxSize size = small ? smallBox : largeBox;

            sizeCm = new Vector3(
                size.width,
                size.height,
                size.depth
            );
        }
        else
        {
            CylinderSize size =
                small ? smallCylinder : largeCylinder;

            sizeCm = new Vector3(
                size.diameter,
                size.height,
                size.diameter
            );
        }

        Vector3 sizeMetres = sizeCm / 100f;
        Vector3 meshSize = template.localBounds.size;

        estimate = Instantiate(
            template,
            surface.point,
            anchor.rotation
        );

        estimate.name =
            $"Estimate - {session.SelectedCategory} {session.SelectedShape}";

        estimate.transform.localScale = new Vector3(
            sizeMetres.x / meshSize.x,
            sizeMetres.y / meshSize.y,
            sizeMetres.z / meshSize.z
        );

        estimate.transform.position +=
            Vector3.up * (surface.point.y - estimate.bounds.min.y);

        // Create a new glowing placement guide.
        CreatePlacementZone(
            surface.point,
            anchor.rotation,
            small
        );

        if (webBoxHandles != null)
        {
            webBoxHandles.Bind(
                estimate,
                small,
                cylinder: !box
            );

            // Reset guidance for the new object.
            webBoxHandles.BeginEstimateGuidance();
        }

        ui = small ? smallUI : largeUI;

        ui.titleText.text = "YOUR SELECTED SIZE (cm)";
        ui.dimensionText.text = DimensionOrder;
        ui.valueText.text = Measurements(session.ActualCm);

        ui.measurementDisplay.SetActive(true);
        ui.lockButton.SetActive(true);
    }

    private void CreatePlacementZone(
        Vector3 contact,
        Quaternion rotation,
        bool small
    )
    {
        Transform template = webBoxHandles
            ? webBoxHandles.PlacementGuideTemplate
            : null;

        if (!template)
            return;

        placementZone =
            new GameObject("A2 Placement Zone").transform;

        placementZone.SetPositionAndRotation(
            contact + Vector3.up * (small ? 0.002f : 0.004f),
            rotation
        );

        Transform guide = Instantiate(
            template,
            placementZone,
            false
        );

        guide.name = "GlowingGuide4Pot";

        Mesh mesh =
            estimate.GetComponent<MeshFilter>().sharedMesh;

        guide.GetComponent<MeshFilter>().sharedMesh = mesh;

        Vector3 unitScale = new Vector3(
            1f / mesh.bounds.size.x,
            1f / mesh.bounds.size.y,
            1f / mesh.bounds.size.z
        );

        guide.localRotation = Quaternion.identity;
        guide.localScale = unitScale;

        guide.localPosition =
            -Vector3.Scale(mesh.bounds.center, unitScale);

        placementPulse = guide.GetComponent<PulseGlow>();

        placementPulse.minScale = 1.35f;
        placementPulse.maxScale = 1.50f;

        guide.GetComponent<MeshRenderer>().shadowCastingMode =
            UnityEngine.Rendering.ShadowCastingMode.Off;

        UpdatePlacementFootprint();

        guide.gameObject.SetActive(true);
    }

    // Updated: Completely hide the Glow after the first grab.
    private void LateUpdate()
    {
        if (!placementZone ||
            !placementZone.gameObject.activeSelf)
        {
            return;
        }

        // The handle script sets HasGrabbedHandle to true
        // after a successful mouse or Quest grab.
        //
        // Disable the whole placement zone rather than
        // simply reducing the glow opacity.
        if ((webBoxHandles &&
             webBoxHandles.HasGrabbedHandle) || locked)
        {
            placementZone.gameObject.SetActive(false);
            return;
        }

        UpdatePlacementFootprint();
    }

    private void UpdatePlacementFootprint()
    {
        Vector3 cm = EstimateCm;

        if (actual)
        {
            cm = Vector3.Max(cm, session.ActualCm);
        }

        float thickness =
            session.SelectedCategory == ObjectsSession.Category.Small
                ? 0.001f
                : 0.002f;

        // Preserve the enlarged placement glow.
        const float footprintMultiplier = 2.5f;

        placementZone.localScale = new Vector3(
            cm.x / 100f * footprintMultiplier,
            thickness,
            cm.z / 100f * footprintMultiplier
        );
    }

    private void RemoveEstimate()
    {
        if (webBoxHandles != null)
            webBoxHandles.Unbind();

        if (placementZone)
        {
            placementZone.gameObject.SetActive(false);

            Destroy(placementZone.gameObject);
            placementZone = null;
        }

        Discard(ref actual);
        Discard(ref transparentActual);
        Discard(ref transparentEstimate);
        Discard(ref estimate);

        if (comparison)
        {
            comparison.actualObjects =
                System.Array.Empty<GameObject>();

            comparison.actualTransparentObjects =
                System.Array.Empty<GameObject>();

            comparison.estimateObject =
                comparison.estimateTransparentObject = null;
        }

        locked = false;
        LockedEstimateCm = Vector3.zero;

        ui?.HideEstimateControls();
        ui = null;
    }
}
