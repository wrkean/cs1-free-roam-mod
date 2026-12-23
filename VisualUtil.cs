using System;
using UnityEngine;

namespace FreeRoam
{
    internal static class VisualUtil
    {
        public static Material CreateMaterial(Color color, Material fallbackMaterial)
        {
            Shader shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Legacy Shaders/Diffuse");
            if (shader == null) shader = Shader.Find("Diffuse");
            if (shader == null) shader = Shader.Find("Unlit/Color");
            if (shader == null) shader = Shader.Find("Sprites/Default");

            Material mat = null;
            if (shader != null)
            {
                mat = new Material(shader);
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
                if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.15f);
            }
            else if (fallbackMaterial != null)
            {
                mat = new Material(fallbackMaterial);
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
            }
            return mat;
        }

        public static GameObject CreatePrimitivePart(Transform parent, PrimitiveType type, string name, Vector3 localPosition, Vector3 localScale, Quaternion localRotation, Material material)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            Collider collider = go.GetComponent<Collider>();
            if (collider != null)
            {
                UnityEngine.Object.Destroy(collider);
            }
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localScale = localScale;
            go.transform.localRotation = localRotation;
            Renderer renderer = go.GetComponent<Renderer>();
            if (renderer != null && material != null)
            {
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                renderer.receiveShadows = true;
            }
            return go;
        }
    }
}
