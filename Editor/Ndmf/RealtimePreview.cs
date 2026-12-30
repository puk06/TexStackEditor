#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using nadena.dev.ndmf.preview;
using net.puk06.TexStackEditor.Editor.Extension;
using net.puk06.TexStackEditor.Utils;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace net.puk06.TexStackEditor.Editor.Ndmf
{
    internal class RealtimePreview : IRenderFilter
    {
        private const string EditorOnlyTag = "EditorOnly";

        /// <summary>
        /// GetTargetGroups が保持する依存情報。
        /// このグループのテクスチャ生成に必要な TSELayerStack だけを扱う。
        /// </summary>
        private sealed class StackInfo
        {
            public readonly TSELayerStack Stack;
            public readonly Texture2D TargetTexture;

            public StackInfo(TSELayerStack stack, Texture2D targetTexture)
            {
                Stack = stack;
                TargetTexture = targetTexture;
            }
        }

        /// <summary>
        /// 最終的な RenderGroup を作る前の、同様の依存Stackを持つレンダラーの集まり。
        /// </summary>
        private sealed class PendingRenderGroup
        {
            public readonly List<StackInfo> Stacks = new();
            public readonly List<Renderer> Renderers = new();
        }

        public ImmutableList<RenderGroup> GetTargetGroups(ComputeContext context)
        {
            var targetRenderGroups = new List<RenderGroup>();

            foreach (var avatarGameObject in context.GetAvatarRoots().Distinct())
            {
                try
                {
                    targetRenderGroups.AddRange(CreateGroupsForAvatar(context, avatarGameObject));
                }
                catch (Exception ex)
                {
                    LogUtils.LogError($"Failed to add renderer for avatar: '{avatarGameObject.name}'.\n{ex}");
                }
            }

            return targetRenderGroups.ToImmutableList();
        }

        private static List<RenderGroup> CreateGroupsForAvatar(ComputeContext context, GameObject avatarGameObject)
        {
            var result = new List<RenderGroup>();

            var layerStacks = context.GetComponentsInChildren<TSELayerStack>(avatarGameObject, true);
            if (layerStacks.Length == 0) return result;

            var activeStacks = GetActiveStacks(context, layerStacks);
            if (activeStacks.Count == 0) return result;

            var pendingGroups = new List<PendingRenderGroup>();

            foreach (var renderer in context.GetComponentsInChildren<Renderer>(avatarGameObject, true))
            {
                if (renderer is not MeshRenderer and not SkinnedMeshRenderer) continue;

                var materials = context.Observe(renderer, i => i.sharedMaterials, (a, b) => a != null && b != null && a.SequenceEqual(b));
                if (materials == null) continue;

                var usedStacks = GetUsedStacks(activeStacks, materials);
                if (usedStacks.Count == 0) continue;

                AddRendererToGroup(pendingGroups, renderer, usedStacks);
            }

            foreach (var pendingGroup in pendingGroups)
            {
                var stacks = pendingGroup.Stacks.Select(info => info.Stack).ToImmutableList();
                result.Add(RenderGroup.For(pendingGroup.Renderers).WithData(stacks));
            }

            return result;
        }

        /// <summary>
        /// 出力に影響するアクティブな TSELayerStack だけを集める。
        /// ここで Observe した値が変わると GetTargetGroups が再実行される。
        /// </summary>
        private static List<StackInfo> GetActiveStacks(ComputeContext context, TSELayerStack[] layerStacks)
        {
            var activeStacks = new List<StackInfo>();

            foreach (var layerStack in layerStacks)
            {
                if (layerStack == null) continue;

                if (!context.ActiveInHierarchy(layerStack.gameObject)) continue;
                if (context.Observe(layerStack.gameObject, go => go.tag) == EditorOnlyTag) continue;

                var targetTexture = context.Observe(layerStack, c => c.TargetTexture, (a, b) => a == b);
                if (targetTexture == null) continue;

                activeStacks.Add(new StackInfo(layerStack, targetTexture));
            }

            return activeStacks;
        }

        private static List<StackInfo> GetUsedStacks(List<StackInfo> activeStacks, Material?[] materials)
        {
            var usedStacks = new List<StackInfo>();

            foreach (var stackInfo in activeStacks)
            {
                bool isUsed = materials.Any(material => material != null && material.HasTexture(stackInfo.TargetTexture));
                if (isUsed) usedStacks.Add(stackInfo);
            }

            return usedStacks;
        }

        /// <summary>
        /// 同じ Stack の組み合わせを使うレンダラーは同じ RenderGroup にまとめる。
        /// Stack の組み合わせが違う場合は別グループにする。
        /// </summary>
        private static void AddRendererToGroup(List<PendingRenderGroup> groups, Renderer renderer, List<StackInfo> usedStacks)
        {
            foreach (var group in groups)
            {
                if (group.Stacks.Count != usedStacks.Count) continue;

                bool sameStacks = true;
                for (int i = 0; i < usedStacks.Count; i++)
                {
                    if (group.Stacks[i].Stack != usedStacks[i].Stack)
                    {
                        sameStacks = false;
                        break;
                    }
                }

                if (sameStacks)
                {
                    group.Renderers.Add(renderer);
                    return;
                }
            }

            var newGroup = new PendingRenderGroup();
            newGroup.Stacks.AddRange(usedStacks);
            newGroup.Renderers.Add(renderer);
            groups.Add(newGroup);
        }

        public Task<IRenderFilterNode> Instantiate(RenderGroup group, IEnumerable<(Renderer, Renderer)> proxyPairs, ComputeContext context)
        {
            Dictionary<Texture2D, Texture2D>? processedTexturesDictionary = null;
            Dictionary<Renderer, Material?[]>? processedMaterialDictionary = new();
            Dictionary<Material, Material>? materialMap = null;

            try
            {
                var targetStacks = group.GetData<ImmutableList<TSELayerStack>>();
                if (targetStacks == null || targetStacks.IsEmpty) return Task.FromResult<IRenderFilterNode>(EmptyNode.Instance);

                var parentComponents = targetStacks.Where(layerStack => layerStack != null).ToArray();
                if (parentComponents.Length == 0) return Task.FromResult<IRenderFilterNode>(EmptyNode.Instance);

                foreach (var layerStack in parentComponents)
                {
                    ObserveStackAndChildNodes(context, layerStack);
                }

                var processedTextures = NdmfProcessor.ProcessAllComponents(parentComponents);
                processedTexturesDictionary = NdmfProcessor.ConvertToTexture2DDictionary(processedTextures);
                ObjectReferenceService.RegisterReplacements(processedTexturesDictionary);

                materialMap = new();

                foreach ((Renderer original, Renderer proxy) in proxyPairs)
                {
                    Material?[] materials = proxy.sharedMaterials;
                    Material?[] newMaterials = (Material?[])materials.Clone();
                    bool changed = false;

                    for (int i = 0; i < materials.Length; i++)
                    {
                        var material = materials[i];
                        if (material == null) continue;

                        if (materialMap.TryGetValue(material, out var cached))
                        {
                            newMaterials[i] = cached;
                            changed = true;
                        }
                        else
                        {
                            var processed = NdmfProcessor.GetProcessedMaterial(materials[i], processedTexturesDictionary);
                            if (processed == null) continue;

                            if (processed != material)
                            {
                                materialMap.Add(material, processed!);
                                newMaterials[i] = processed;
                                changed = true;
                            }
                        }
                    }

                    if (changed)
                        processedMaterialDictionary[original] = newMaterials;
                }

                return Task.FromResult<IRenderFilterNode>(new TextureReplacerNode(processedMaterialDictionary, processedTexturesDictionary.Values, materialMap.Values));
            }
            catch (Exception ex)
            {
                LogUtils.LogError($"Failed to instantiate.\n{ex}");
                if (processedTexturesDictionary != null)
                {
                    foreach (var texture in processedTexturesDictionary.Values)
                        Object.DestroyImmediate(texture);
                    processedTexturesDictionary.Clear();
                    processedTexturesDictionary = null;
                }

                if (processedMaterialDictionary != null)
                {
                    if (materialMap != null)
                    {
                        foreach (var material in materialMap.Values)
                            Object.DestroyImmediate(material);
                    }
                    processedMaterialDictionary.Clear();
                    processedMaterialDictionary = null;
                }

                return Task.FromResult<IRenderFilterNode>(EmptyNode.Instance);
            }
        }

        /// <summary>
        /// この Stack の出力に影響する変更だけを監視する。
        /// Stack 配下のレイヤーノードに限定することで、他の Stack の変更では再実行されない。
        /// </summary>
        private static void ObserveStackAndChildNodes(ComputeContext context, TSELayerStack layerStack)
        {
            context.Observe(layerStack, c => c.TargetTexture, (a, b) => a == b);
            context.ActiveInHierarchy(layerStack.gameObject);
            context.Observe(layerStack.gameObject, go => go.tag);

            var childNodeComponents = context.GetComponentsInChildren<TSELayerNode>(layerStack.gameObject, true);
            foreach (var childNodeComponent in childNodeComponents)
            {
                if (childNodeComponent == null) continue;

                context.Observe(childNodeComponent);
                context.ActiveInHierarchy(childNodeComponent.gameObject);
                context.Observe(childNodeComponent.gameObject, go => go.tag);
            }
        }

        private class TextureReplacerNode : IRenderFilterNode, IDisposable
        {
            private IEnumerable<Texture2D>? _processedTextures;
            private Dictionary<Renderer, Material?[]>? _processedMaterialDictionary;
            private IEnumerable<Material>? _createdMaterials;

            public RenderAspects WhatChanged { get; private set; } = RenderAspects.Texture | RenderAspects.Material;

            public TextureReplacerNode(Dictionary<Renderer, Material?[]>? processedMaterialDictionary, IEnumerable<Texture2D>? processedTextures, IEnumerable<Material>? createdMaterials)
            {
                _processedMaterialDictionary = processedMaterialDictionary;
                _processedTextures = processedTextures;
                _createdMaterials = createdMaterials;
            }

            public void OnFrame(Renderer original, Renderer proxy)
            {
                try
                {
                    if (_processedMaterialDictionary?.TryGetValue(original, out Material?[] processedMaterials) ?? false)
                    {
                        proxy.sharedMaterials = processedMaterials;
                    }
                }
                catch (Exception ex)
                {
                    LogUtils.LogError("Error occurred while rendering proxy.\n" + ex);
                }
            }

            public void Dispose()
            {
                if (_processedTextures != null)
                {
                    foreach (var texture in _processedTextures)
                        Object.DestroyImmediate(texture);
                    _processedTextures = null;
                }

                if (_createdMaterials != null)
                {
                    foreach (var material in _createdMaterials)
                        Object.DestroyImmediate(material);
                    _createdMaterials = null;
                }

                if (_processedMaterialDictionary != null)
                {
                    _processedMaterialDictionary.Clear();
                    _processedMaterialDictionary = null;
                }
            }
        }
    
        /// <summary>
        /// 何もしないステートレスなノード。複数のグループ・世代で共有する。
        /// 状態や破棄対象のリソースを持たせないこと。
        /// </summary>
        private sealed class EmptyNode : IRenderFilterNode
        {
            public static readonly EmptyNode Instance = new();

            private EmptyNode()
            {
            }

            public RenderAspects WhatChanged => 0;

            public void OnFrame(Renderer original, Renderer proxy)
            {
                // Do nothing
            }
        }
    }
}
