using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Unity.Cloud.Assets;
using Unity.Cloud.Common;
using Unity.Cloud.Identity;
using Unity.Industry.Viewer.Identity;
using Unity.Industry.Viewer.Shared;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Unity.Industry.Viewer.Assets
{
    public partial class AssetsController
    {
        #region IDataset

        // Handles the request to trigger a 3D data streaming transformation for an asset.
        private void Trigger3DdsTransformation(IAsset asset, bool waitForTransformationFinalState, Action<TransformationProperties?, string, CancellationTokenSource> callback)
        {
            var cancellationTokenSource = new CancellationTokenSource();
            callback?.Invoke(null, null, cancellationTokenSource);
            _ = TriggerTransformation(cancellationTokenSource.Token);
            return;

            async Task TriggerTransformation(CancellationToken cancellationToken)
            {
                try
                {
                    var sourceDataset = await asset.GetSourceDatasetAsync(cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (sourceDataset == null)
                    {
                        callback?.Invoke(null, "Source dataset not found", null);
                        return;
                    }

                    var transformations = sourceDataset.ListTransformationsAsync(Range.All, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    await foreach (var existingTransformation in transformations)
                    {
                        var exisitingTransformationProperties = await existingTransformation.GetPropertiesAsync(cancellationToken);
                        cancellationToken.ThrowIfCancellationRequested();

                        if (exisitingTransformationProperties.WorkflowType == WorkflowType.Data_Streaming
                            && (exisitingTransformationProperties.Status is TransformationStatus.Pending or TransformationStatus.Running or TransformationStatus.Queued))
                        {
                            callback?.Invoke(exisitingTransformationProperties, null, null);
                            if (waitForTransformationFinalState) await WaitForTransaction(existingTransformation);
                            return;
                        }
                    }
                    var assetProperties = await asset.GetPropertiesAsync(cancellationToken);
                    if (assetProperties.State == AssetState.Frozen)
                    {
                        Debug.Log("Asset Creation: 3DDS, creating unfrozen version...");
                        asset = await asset.CreateUnfrozenVersionAsync(cancellationToken);
                        cancellationToken.ThrowIfCancellationRequested();

                        sourceDataset = await asset.GetSourceDatasetAsync(cancellationToken);
                        cancellationToken.ThrowIfCancellationRequested();
                    }

                    var transformationCreation = new TransformationCreation()
                    {
                        WorkflowType = WorkflowType.Data_Streaming
                    };

                    Debug.Log("Asset Creation: 3DDS, starting transformation...");
                    var transformationDescriptor = await sourceDataset.StartTransformationAsync(transformationCreation, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    var transformation = await sourceDataset.GetTransformationAsync(transformationDescriptor.Descriptor.TransformationId, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    var transformationProperties = await transformation.GetPropertiesAsync(cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    // This gives opportunity to cancel freezing from callback if needed
                    callback.Invoke(transformationProperties, null, null);
                    cancellationToken.ThrowIfCancellationRequested();

                    Debug.Log($"Asset Creation: 3DDS, transformation started with status {transformationProperties.Status}");
                    if (transformationProperties.Status is
                           TransformationStatus.Pending
                        or TransformationStatus.Running
                        or TransformationStatus.Queued
                        or TransformationStatus.Succeeded)
                    {
                        Debug.Log("Asset Creation: 3DDS, request freezing asset after transformation...");
                        var freeze = new AssetFreeze("Freeze after transformation")
                        {
                            Operation = AssetFreezeOperation.WaitOnTransformations,
                            ChangeLog = "Freeze after transformation"
                        };

                        await asset.FreezeAsync(freeze, cancellationToken);
                        cancellationToken.ThrowIfCancellationRequested();
                    }

                    if (waitForTransformationFinalState) await WaitForTransaction(transformation);
                }
                catch (OperationCanceledException)
                {
                    //Debug.Log($"Asset Creation: 3DDS Task for '{asset.Name}' was canceled.");
                    callback?.Invoke(null, "Operation canceled", null);
                    return;
                }
                catch (Exception exception)
                {
                    //Debug.LogError($"Asset Creation: exception in 3DDS Task for '{asset.Name}': {exception}");
                    callback?.Invoke(null, exception.Message, null);
                    return;
                }

                return;

                async Task WaitForTransaction(ITransformation transformation)
                {
                    while (!cancellationToken.IsCancellationRequested)
                    {
                        await Task.Delay(1000, cancellationToken);
                        cancellationToken.ThrowIfCancellationRequested();
                        await transformation.RefreshAsync(cancellationToken);
                        cancellationToken.ThrowIfCancellationRequested();
                        var transformationProperites = await transformation.GetPropertiesAsync(cancellationToken);
                        cancellationToken.ThrowIfCancellationRequested();
                        callback?.Invoke(transformationProperites, null, null);

                        if (transformationProperites.Status is
                            TransformationStatus.Succeeded
                            or TransformationStatus.Failed
                            or TransformationStatus.Error
                            or TransformationStatus.Terminated
                            or TransformationStatus.Skipped
                            or TransformationStatus.TimedOut)
                        {
                            Debug.Log($"Asset Creation: 3DDS, transformation ended with status {transformationProperites.Status}");
                            break;
                        }
                    }
                }
            }
        }
        
#endregion
    }
}
