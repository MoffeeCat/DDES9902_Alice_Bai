using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class ObjectsDimensionInput : MonoBehaviour
{
    [Serializable]
    private class Form
    {
        public TMP_InputField widthOrDiameter;
        public TMP_Text widthOrDiameterLabel;
        public GameObject depthRow;
        public TMP_InputField depth;
        public TMP_InputField height;
        public Button confirm;
    }

    [SerializeField] private ObjectsSession session;
    [SerializeField] private Form[] forms = Array.Empty<Form>();
    [Serializable]
    private class Pages
    {
        public GameObject selectionPage, dimensionsPage, keyboardRoot, depthFieldRoot;
        public TMP_Text selectedObjectLabel, rangeLabel, widthOrDiameterTitle;
        public TMP_Text widthOrDiameterValue, depthValue, heightValue, keyboardPreview;
        public GameObject widthHighlight, depthHighlight, heightHighlight;
        public TMP_Text confirmCaption, measurementFeedbackText;
    }
    [Header("EZPZ world-space pages")]
    [SerializeField] private Pages entrance, local, largeLocal;
    private Pages pages, retryPages;
    private MaterialColourModifier confirmColours;
    private Color neutralColour;
    private bool attemptedConfirm;
    private Transform widthRow, heightRow;
    private Vector3 boxWidthPosition, boxHeightPosition;

    private bool Editing => session.SelectedShape != ObjectsSession.Shape.None && !session.Confirmed
        && (pages.dimensionsPage == null || pages.dimensionsPage.activeInHierarchy);

    private readonly string[] draft = { "", "", "" };
    private int activeAxis = -1;

    private void Awake()
    {
        foreach (Form form in forms)
        {
            Bind(form.widthOrDiameter, 0);
            Bind(form.height, 1);
            Bind(form.depth, 2);
            form.confirm.onClick.AddListener(Confirm);
        }
        local.selectionPage.SetActive(false);
        largeLocal.selectionPage.SetActive(false);
        pages = entrance;
        CachePageControls();
        session.SelectionChanged += OpenDimensions;
        SetVisible(pages.dimensionsPage, false);
        ResetDraft();
    }

    private void CachePageControls()
    {
        var button = pages.confirmCaption != null ? pages.confirmCaption.GetComponentInParent<InteractableGeneral>(true) : null;
        if (button != null)
        {
            confirmColours = button.GetComponentInChildren<MaterialColourModifier>(true);
            if (confirmColours != null)
                neutralColour = confirmColours.GetComponent<Renderer>().sharedMaterial.color;
        }
        var fieldGroup = pages.depthFieldRoot != null ? pages.depthFieldRoot.transform.parent : null;
        if (fieldGroup != null)
        {
            widthRow = fieldGroup.Find("Width or Diameter");
            heightRow = fieldGroup.Find("Height");
            if (widthRow != null && heightRow != null)
            {
                boxWidthPosition = widthRow.localPosition;
                boxHeightPosition = heightRow.localPosition;
            }
        }

    }

    private void OnDestroy()
    {
        if (session != null) session.SelectionChanged -= OpenDimensions;
    }

    private void OpenDimensions()
    {
        bool selected = session.SelectedShape != ObjectsSession.Shape.None;
        if (selected)
            retryPages = session.SelectedCategory == ObjectsSession.Category.Small ? local : largeLocal;
        else if (retryPages != null && pages != retryPages)
        {
            CloseKeyboard();
            SetVisible(pages.selectionPage, false);
            SetVisible(pages.dimensionsPage, false);
            if (widthRow && heightRow)
            {
                widthRow.localPosition = boxWidthPosition;
                heightRow.localPosition = boxHeightPosition;
            }
            pages = retryPages;
            CachePageControls();
        }
        if (widthRow != null && heightRow != null)
        {
            // Horizontal on this world-space page is the field group's local Z axis.
            float inset = session.SelectedShape == ObjectsSession.Shape.Cylinder
                ? (boxHeightPosition.z - boxWidthPosition.z) * 0.125f : 0f;
            widthRow.localPosition = boxWidthPosition + Vector3.forward * inset;
            heightRow.localPosition = boxHeightPosition - Vector3.forward * inset;
        }
        SetVisible(pages.selectionPage, !selected);

        SetVisible(pages.dimensionsPage, selected);
        ResetDraft();
    }

    private void LateUpdate()
    {
        if (activeAxis >= 0 && !Editing) CloseKeyboard();
    }

    private void OnDisable() => CloseKeyboard();

    private void CloseKeyboard()
    {
        activeAxis = -1;
        SetVisible(pages.keyboardRoot, false);
        SetVisible(pages.widthHighlight, false);
        SetVisible(pages.heightHighlight, false);
        SetVisible(pages.depthHighlight, false);
    }

    public void SelectWidthOrDiameter() => Activate(0);
    public void SelectHeight() => Activate(1);
    public void SelectDepth() => Activate(2);

    private void Activate(int axis)
    {
        if (!Editing || (axis == 2 && session.SelectedShape != ObjectsSession.Shape.Box)) return;
        activeAxis = axis;
        SetVisible(pages.keyboardRoot, true);
        Refresh();
    }

    public void AppendDigit(string digit)
    {
        if (!Editing || activeAxis < 0 || digit == null || digit.Length != 1
            || digit[0] < '0' || digit[0] > '9' || draft[activeAxis].Length >= 3) return;
        SetActiveFieldText(draft[activeAxis] + digit);
    }

    public void Backspace()
    {
        if (!Editing || activeAxis < 0 || draft[activeAxis].Length == 0) return;
        SetActiveFieldText(draft[activeAxis].Substring(0, draft[activeAxis].Length - 1));
    }

    public void ClearField() => SetActiveFieldText("");

    private static void SetVisible(GameObject item, bool visible)
    {
        if (item != null && item.activeSelf != visible) item.SetActive(visible);
    }

    private static void Label(TMP_Text label, string value)
    {
        if (label != null) label.text = value;
    }

    private void Bind(TMP_InputField field, int axis)
    {
        field.contentType = TMP_InputField.ContentType.IntegerNumber;
        field.characterLimit = 3;
        field.onSelect.AddListener(_ => Activate(axis));
        field.onValueChanged.AddListener(value => SetValue(axis, value));
    }

    private void ResetDraft()
    {
        attemptedConfirm = false;
        CloseKeyboard();
        for (int i = 0; i < draft.Length; i++) draft[i] = "";
        Refresh();
    }

    public void SetActiveFieldText(string value)
    {
        if (activeAxis >= 0) SetValue(activeAxis, value);
    }

    private void SetValue(int axis, string value)
    {
        if (!Editing) return;
        value = value ?? "";
        if (value.Length > 3 || Array.Exists(value.ToCharArray(), c => c < '0' || c > '9'))
        {
            Refresh();
            return;
        }
        draft[axis] = value;
        Refresh();
    }

    private static int Parse(string text)
    {
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int cm) ? cm : 0;
    }

    private Vector3Int Dimensions()
    {
        int x = Parse(draft[0]);
        int z = session.SelectedShape == ObjectsSession.Shape.Cylinder ? x : Parse(draft[2]);
        return new Vector3Int(x, Parse(draft[1]), z);
    }

    private void Refresh()
    {
        bool box = session.SelectedShape == ObjectsSession.Shape.Box;
        bool editable = session.SelectedShape != ObjectsSession.Shape.None && !session.Confirmed;
        bool valid = editable && session.IsValid(Dimensions());
        bool selected = session.SelectedShape != ObjectsSession.Shape.None;
        Label(pages.selectedObjectLabel, selected ? $"{session.SelectedCategory} {session.SelectedShape}" + (pages != entrance ? (session.SelectedCategory == ObjectsSession.Category.Small ? " · Table" : " · Floor") : "") : "----");
        Label(pages.widthOrDiameterTitle, box ? "Width (cm)" : "Diameter (cm)");
        SetVisible(pages.depthFieldRoot, box);
        Label(pages.widthOrDiameterValue, DisplayValue(0));
        Label(pages.heightValue, DisplayValue(1));
        Label(pages.depthValue, DisplayValue(2));
        Label(pages.keyboardPreview, activeAxis >= 0 ? draft[activeAxis] + "_" : "");
        SetVisible(pages.widthHighlight, activeAxis == 0);
        SetVisible(pages.heightHighlight, activeAxis == 1);
        SetVisible(pages.depthHighlight, activeAxis == 2);
        Label(pages.confirmCaption, "Confirm Dimensions");
        string error = attemptedConfirm && selected && !valid && !session.Confirmed ? FirstError(box) : null;
        Label(pages.measurementFeedbackText, valid ? "Measurements are valid. Ready to continue!"
            : error ?? "Enter all measurements to continue.");
        UpdateConfirmColour(valid ? new Color(0.32f, 0.76f, 0.44f)
            : error != null ? new Color(0.93f, 0.40f, 0.37f) : neutralColour);
        if (selected && pages.rangeLabel != null)
        {
            var limits = session.SelectedLimits;
            Vector3Int min = limits.minimumCm;
            Vector3Int max = limits.maximumCm;
            pages.rangeLabel.text = box
                ? $"W {Range(min.x, max.x)} | D {Range(min.z, max.z)} | H {Range(min.y, max.y)}"
                : $"Diameter {Range(Mathf.Max(min.x, min.z), Mathf.Min(max.x, max.z))} | Height {Range(min.y, max.y)}";
        }
        foreach (Form form in forms)
        {
            form.widthOrDiameterLabel.text = box ? "Width (cm)" : "Diameter (cm)";
            form.depthRow.SetActive(box);
            Sync(form.widthOrDiameter, draft[0], editable);
            Sync(form.height, draft[1], editable);
            Sync(form.depth, draft[2], editable && box);
            form.confirm.interactable = editable;
        }
    }

    private string FirstError(bool box)
    {
        return FieldError(0, box ? "Width" : "Diameter", !box)
            ?? (box ? FieldError(2, "Depth", false) : null)
            ?? FieldError(1, "Height", false);
    }

    private string FieldError(int axis, string name, bool diameter)
    {
        if (draft[axis].Length == 0) return $"{name} is required.";
        var limits = session.SelectedLimits;
        int value = Parse(draft[axis]);
        if (limits.Allows(axis, value) && (!diameter || limits.Allows(2, value))) return null;
        int min = limits.minimumCm[axis];
        int max = limits.maximumCm[axis];
        if (diameter)
        {
            min = Mathf.Max(min, limits.minimumCm.z);
            max = Mathf.Min(max, limits.maximumCm.z);
        }
        return $"{name} must be between {Range(min, max)} cm.";
    }

    private void UpdateConfirmColour(Color colour)
    {
        if (confirmColours == null) return;
        // EZPZ uses slot 0 on hover exit and slot 1 on hover enter.
        var palette = confirmColours.alternativeColours;
        if (palette == null || palette.Length < 2) return;
        bool hovered = confirmColours.currentMaterialColour == palette[1];
        palette[0] = colour;
        palette[1] = Color.Lerp(colour, Color.white, 0.24f);
        confirmColours.currentMaterialColour = hovered ? palette[1] : palette[0];
    }

    private static void Sync(TMP_InputField field, string value, bool editable)
    {
        if (field.text != value) field.SetTextWithoutNotify(value);
        field.interactable = editable;
    }

    private string DisplayValue(int axis) => draft[axis].Length == 0 ? "----" : draft[axis] + " cm";

    private static string Range(int min, int max)
    {
        max = Mathf.Min(999, max);
        return min > 0 && min <= max ? $"{min}–{max}" : "unavailable";
    }

    public void Confirm()
    {
        if (!Editing) return;
        if (!session.TryConfirm(Dimensions()))
        {
            attemptedConfirm = true;
            Refresh();
            return;
        }
        CloseKeyboard();
        Refresh();
        SetVisible(pages.dimensionsPage, false);
    }
}
