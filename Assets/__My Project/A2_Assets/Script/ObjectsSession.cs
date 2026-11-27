using System;
using UnityEngine;

public sealed class ObjectsSession : MonoBehaviour
{
    public enum Shape { None, Box, Cylinder }
    public enum Category { None, Small, Large }

    [Serializable]
    public class Limits
    {
        [Tooltip("World axes in cm: X width, Y height, Z depth. Diameter must fit X and Z.")]
        public Vector3Int minimumCm;
        public Vector3Int maximumCm;

        public bool Allows(int axis, int value)
        {
            return minimumCm[axis] > 0 && value >= minimumCm[axis] && value <= maximumCm[axis];
        }
    }

    [Header("Actual Size Input Ranges (cm)")]
    [SerializeField] private Limits smallBox = new Limits
    {
        minimumCm = new Vector3Int(5, 5, 5), maximumCm = new Vector3Int(75, 65, 55)
    };
    [SerializeField] private Limits smallCylinder = new Limits
    {
        minimumCm = new Vector3Int(5, 5, 5), maximumCm = new Vector3Int(40, 65, 40)
    };
    [SerializeField] private Limits largeBox = new Limits
    {
        minimumCm = new Vector3Int(25, 20, 25), maximumCm = new Vector3Int(250, 200, 180)
    };
    [SerializeField] private Limits largeCylinder = new Limits
    {
        minimumCm = new Vector3Int(25, 20, 25), maximumCm = new Vector3Int(120, 200, 120)
    };

    [SerializeField] private Transform smallDisplayAnchor;
    [SerializeField] private Transform largeDisplayAnchor;

    public Shape SelectedShape { get; private set; }
    public Category SelectedCategory { get; private set; }
    public Transform DisplayAnchor => SelectedCategory == Category.Small ? smallDisplayAnchor :
        SelectedCategory == Category.Large ? largeDisplayAnchor : null;
    public bool Confirmed { get; private set; }
    public Vector3Int ActualCm { get; private set; }
    public event Action SelectionChanged;
    public event Action DimensionsConfirmed;

    public void ResetSelection() => Select(Shape.None, Category.None);

    public void SelectSmallBox() => Select(Shape.Box, Category.Small);
    public void SelectSmallCylinder() => Select(Shape.Cylinder, Category.Small);
    public void SelectLargeBox() => Select(Shape.Box, Category.Large);
    public void SelectLargeCylinder() => Select(Shape.Cylinder, Category.Large);

    private void Select(Shape shape, Category category)
    {
        SelectedShape = shape;
        SelectedCategory = category;
        Confirmed = false;
        ActualCm = Vector3Int.zero;
        SelectionChanged?.Invoke();
    }

    public Limits SelectedLimits
    {
        get
        {
            bool cylinder = SelectedShape == Shape.Cylinder;
            if (SelectedCategory == Category.Small) return cylinder ? smallCylinder : smallBox;
            return cylinder ? largeCylinder : largeBox;
        }
    }

    public bool IsValid(Vector3Int cm)
    {
        Limits limits = SelectedLimits;
        return SelectedShape != Shape.None && limits.Allows(0, cm.x) && limits.Allows(1, cm.y)
            && limits.Allows(2, cm.z) && (SelectedShape != Shape.Cylinder || cm.x == cm.z);
    }

    public bool TryConfirm(Vector3Int cm)
    {
        if (Confirmed || !IsValid(cm)) return false;
        ActualCm = cm;
        Confirmed = true;
        DimensionsConfirmed?.Invoke();
        Debug.Log($"Confirmed {SelectedCategory} {SelectedShape}: X={cm.x}, Y={cm.y}, Z={cm.z} cm", this);
        return true;
    }
}
