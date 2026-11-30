using System.Collections.Generic;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Moruton.Gimmicks.Editor
{
    // プレビュー描画・ドロップゾーン管理
    public partial class MetamorphoseWindow
    {
        private Color _lastGimmickColor;
        private float _previewRefreshTime = -1f;
        private readonly Dictionary<Object, Texture2D> _previewTexCache = new();
        private readonly HashSet<Texture2D> _ownedPreviewTextures = new();

        // ドロップゾーンとプロパティの対応
        private static readonly (string dropzoneName, string propertyPath, string previewName)[] DropzoneBindings =
        {
            ("off-dropzone", "offTargets", "off-preview"),
            ("head-dropzone", "headItems", "head-preview"),
            ("body-dropzone", "bodyItems", "body-preview"),
            ("hand-dropzone", "handItems", "hand-preview"),
            ("leg-dropzone", "legItems", "leg-preview"),
        };

        #region Preview

        private void RegisterPreviewCallbacks()
        {
            // ドロップゾーンの登録
            foreach (var (dropzoneName, propertyPath, previewName) in DropzoneBindings)
            {
                SetupDropzone(dropzoneName, propertyPath, previewName);
            }

            // 色変更コールバック
            var colorSlot = _root.Q<VisualElement>("page0-slot-gimmickColor");
            if (colorSlot != null)
            {
                var pf = colorSlot.Q<PropertyField>();
                if (pf != null)
                {
                    pf.RegisterValueChangeCallback(evt =>
                    {
                        _so.ApplyModifiedProperties();
                        MetamorphoseSetupService.ApplyGimmickColor(_target);
                    });
                }
            }
        }

        private void SetupDropzone(string dropzoneName, string propertyPath, string previewName)
        {
            var dropzone = _root.Q<VisualElement>(dropzoneName);
            if (dropzone == null) return;

            // ドラッグ中のハイライト
            dropzone.RegisterCallback<DragEnterEvent>(e =>
            {
                dropzone.AddToClassList("drag-hover");
            });
            dropzone.RegisterCallback<DragLeaveEvent>(e =>
            {
                dropzone.RemoveFromClassList("drag-hover");
            });

            // ★ これがないとドラッグを受け付けてくない
            dropzone.RegisterCallback<DragUpdatedEvent>(e =>
            {
                DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            });

            // ドロップ処理
            dropzone.RegisterCallback<DragPerformEvent>(e =>
            {
                dropzone.RemoveFromClassList("drag-hover");
                DragAndDrop.AcceptDrag();

                var draggedObjects = DragAndDrop.objectReferences;
                if (draggedObjects == null || draggedObjects.Length == 0) return;

                _so.Update();
                var prop = _so.FindProperty(propertyPath);
                if (prop == null || !prop.isArray) return;

                bool added = false;
                foreach (var obj in draggedObjects)
                {
                    GameObject go = null;
                    if (obj is GameObject directGo)
                        go = directGo;
                    else if (obj is Component comp)
                        go = comp.gameObject;

                    if (go == null) continue;

                    // 重複チェック
                    bool exists = false;
                    for (int i = 0; i < prop.arraySize; i++)
                    {
                        if (prop.GetArrayElementAtIndex(i).objectReferenceValue == go)
                        {
                            exists = true;
                            break;
                        }
                    }

                    if (!exists)
                    {
                        prop.InsertArrayElementAtIndex(prop.arraySize);
                        prop.GetArrayElementAtIndex(prop.arraySize - 1).objectReferenceValue = go;
                        added = true;
                    }
                }

                if (added)
                {
                    _so.ApplyModifiedProperties();
                    UpdatePartPreview(previewName, propertyPath);
                    _previewRefreshTime = Time.realtimeSinceStartup + 0.15f;
                }
            });
        }

        private void UpdateAllPreviews()
        {
            foreach (var (dropzoneName, propertyPath, previewName) in DropzoneBindings)
                UpdatePartPreview(previewName, propertyPath);

            var colaboContainer = _root.Q<VisualElement>("colabo-image-container");
            if (colaboContainer != null)
            {
                colaboContainer.Clear();
                if (_target.colaboShopTex != null)
                {
                    var img = new Image { image = _target.colaboShopTex };
                    img.AddToClassList("colabo-shop-image");
                    colaboContainer.Add(img);
                }
            }
        }

        private void UpdatePartPreview(string previewElementName, string propertyPath)
        {
            var container = _root.Q<VisualElement>(previewElementName);
            if (container == null) return;

            container.Clear();

            var prop = _so.FindProperty(propertyPath);
            if (prop == null || !prop.isArray) return;

            // ドロップゾーンのラベル更新（参照切れを除外した実効件数を表示）
            var dropzoneName = GetDropzoneNameForPreview(previewElementName);
            if (dropzoneName != null)
            {
                var dropzone = _root.Q<VisualElement>(dropzoneName);
                if (dropzone != null)
                {
                    var dropLabel = dropzone.Q<Label>(className: "mesh-dropzone-label");
                    if (dropLabel != null)
                    {
                        int validCount = 0;
                        for (int i = 0; i < prop.arraySize; i++)
                        {
                            if (prop.GetArrayElementAtIndex(i).objectReferenceValue as GameObject != null)
                                validCount++;
                        }
                        dropLabel.text = validCount == 0 ? "" : validCount.ToString();
                    }
                }
            }

            for (int i = 0; i < prop.arraySize; i++)
            {
                var go = prop.GetArrayElementAtIndex(i).objectReferenceValue as GameObject;

                // プレビューアイテム（画像＋削除ボタン）。参照切れも表示して削除可能にする
                var item = new VisualElement();
                item.AddToClassList("preview-item");

                if (go != null)
                {
                    var previewTex = GetPreviewTexture(go);

                    var img = new Image();
                    if (previewTex != null)
                        img.image = previewTex;
                    img.AddToClassList("preview-thumb-large");
                    item.Add(img);

                    // メッシュ名
                    var nameLabel = new Label(go.name);
                    nameLabel.AddToClassList("preview-name");
                    item.Add(nameLabel);
                }
                else
                {
                    item.AddToClassList("missing");

                    // 画像の代わりの空枠（通常サムネイルと同サイズ）
                    var placeholder = new VisualElement();
                    placeholder.AddToClassList("preview-thumb-placeholder");
                    item.Add(placeholder);

                    var missingLabel = new Label("参照なし");
                    missingLabel.AddToClassList("preview-name");
                    item.Add(missingLabel);
                }

                // 削除ボタン
                var capturedPath = propertyPath;
                var capturedIndex = i;
                var capturedPreview = previewElementName;
                var removeBtn = new Button(() =>
                {
                    _so.Update();
                    var p = _so.FindProperty(capturedPath);
                    if (p != null && p.isArray && capturedIndex < p.arraySize)
                    {
                        p.DeleteArrayElementAtIndex(capturedIndex);
                        _so.ApplyModifiedProperties();
                        UpdatePartPreview(capturedPreview, capturedPath);
                    }
                });
                removeBtn.text = "x";
                removeBtn.AddToClassList("preview-remove-btn");
                item.Add(removeBtn);

                container.Add(item);
            }
        }

        private string GetDropzoneNameForPreview(string previewName)
        {
            return previewName switch
            {
                "off-preview" => "off-dropzone",
                "head-preview" => "head-dropzone",
                "body-preview" => "body-dropzone",
                "hand-preview" => "hand-dropzone",
                "leg-preview" => "leg-dropzone",
                _ => null,
            };
        }

        private Texture2D GetPreviewTexture(GameObject go)
        {
            if (go == null) return null;

            // キャッシュチェック
            if (_previewTexCache.TryGetValue(go, out var cached))
                return cached;

            // クローズアップレンダリングを先に試す（ズーム済み）
            var tex = RenderCloseUpPreview(go);
            if (tex != null)
            {
                _previewTexCache[go] = tex;
                _ownedPreviewTextures.Add(tex);
                return tex;
            }

            // フォールバック: AssetPreview
            tex = AssetPreview.GetAssetPreview(go);
            if (tex != null)
            {
                _previewTexCache[go] = tex;
                return tex;
            }

            tex = AssetPreview.GetMiniThumbnail(go);
            if (tex != null)
            {
                _previewTexCache[go] = tex;
                return tex;
            }

            return null;
        }

        private static Texture2D RenderCloseUpPreview(GameObject sourceGo)
        {
            if (sourceGo == null) return null;

            var renderers = sourceGo.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return null;

            var preview = new PreviewRenderUtility();
            GameObject tempInstance = null;
            try
            {
                // ★ Instantiateしないと元のオブジェクトがプレビューシーンに移動して消える
                tempInstance = Object.Instantiate(sourceGo);
                tempInstance.hideFlags = HideFlags.HideAndDontSave;
                preview.AddSingleGO(tempInstance);

                var bounds = renderers[0].bounds;
                for (int i = 1; i < renderers.Length; i++)
                    bounds.Encapsulate(renderers[i].bounds);

                float maxDim = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
                if (maxDim <= 0f) maxDim = 1f;

                float halfFov = preview.camera.fieldOfView * 0.5f * Mathf.Deg2Rad;
                float dist = maxDim / (2f * Mathf.Tan(halfFov)) * 0.75f;

                Vector3 center = bounds.center;
                preview.camera.transform.position = center - Vector3.forward * dist;
                preview.camera.transform.LookAt(center);
                preview.camera.nearClipPlane = 0.001f;
                preview.camera.farClipPlane = dist + maxDim * 2f;

                preview.camera.Render();
                return preview.EndPreview() as Texture2D;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (tempInstance != null)
                    Object.DestroyImmediate(tempInstance);
                preview.Cleanup();
            }
        }

        private bool HasAnyMissingPreview()
        {
            foreach (var (_, propertyPath, _) in DropzoneBindings)
            {
                var prop = _so.FindProperty(propertyPath);
                if (prop == null || !prop.isArray) continue;

                for (int i = 0; i < prop.arraySize; i++)
                {
                    var go = prop.GetArrayElementAtIndex(i).objectReferenceValue as GameObject;
                    if (go == null) continue;
                    if (!_previewTexCache.ContainsKey(go))
                        return true;
                }
            }
            return false;
        }

        private void ClearPreviewCache()
        {
            foreach (var tex in _ownedPreviewTextures)
            {
                if (tex != null) Object.DestroyImmediate(tex);
            }
            _ownedPreviewTextures.Clear();
            _previewTexCache.Clear();
        }

        #endregion
    }
}
