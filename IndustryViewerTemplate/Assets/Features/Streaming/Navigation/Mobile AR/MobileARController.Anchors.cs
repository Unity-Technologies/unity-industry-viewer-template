using System;
using Unity.Industry.Viewer.Shared;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Industry.Viewer.Streaming;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.Management;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.AR.Inputs;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.EventSystems;
using UnityEngine.Serialization;
using UnityEngine.XR.ARSubsystems;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Unity.Industry.Viewer.Assets;
using Unity.Cloud.Assets;
using Unity.Cloud.HighPrecision.Runtime;
using Unity.Cloud.DataStreaming.Runtime;
using Unity.Mathematics;

#if UNITY_IOS && !UNITY_EDITOR
using AssetInfo = Unity.Industry.Viewer.Assets.AssetInfo;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine.XR.ARKit;
using Unity.Collections;
#endif

namespace Unity.Industry.Viewer.Navigation.MobileAR
{
    public partial class MobileARController
    {
        public void SaveSpatialAnchor()
        {
#if UNITY_IOS && !UNITY_EDITOR
            StartCoroutine(SaveWorldMap());
            
            IEnumerator SaveWorldMap()
            {
                m_IsSavingMap = true;
                AssetsController.PauseResumeVersionChecking?.Invoke(true);
                var sessionSubsystem = (ARKitSessionSubsystem)ARSession.subsystem;
                if (sessionSubsystem == null)
                {
                    WorldAnchorFileSave?.Invoke(false, "No subsystem available");
                    m_IsSavingMap = false;
                    Debug.LogError("No session subsystem available. Could not save.");
                    AssetsController.PauseResumeVersionChecking?.Invoke(false);
                    yield break;
                }

                ARAnchor arAnchor;
                
                if (!TransformController.Instance.gameObject.TryGetComponent(out arAnchor))
                {
                    arAnchor = TransformController.Instance.transform.gameObject.AddComponent<ARAnchor>();
                }

                if (arAnchor == null)
                {
                    WorldAnchorFileSave?.Invoke(false, "No AR Anchor available");
                    m_IsSavingMap = false;
                    Debug.LogError("No AR Anchor available");
                    AssetsController.PauseResumeVersionChecking?.Invoke(false);
                    yield break;
                }
                
                yield return new WaitForEndOfFrame();

                float distance = 0f;
                ARPlane closestPlane = null;
                foreach (var trackable in m_ARPlaneManager.trackables)
                {
                    var planeDistance =
 Vector3.Distance(trackable.transform.position, TransformController.Instance.transform.position);
                    if(distance == 0 || planeDistance < distance)
                    {
                        distance = planeDistance;
                        closestPlane = trackable;
                    }
                }
                
                var request = sessionSubsystem.GetARWorldMapAsync();
            
                while (!request.status.IsDone())
                    yield return null;
                
                if (request.status.IsError())
                {
                    WorldAnchorFileSave?.Invoke(false, "Session serialization failed");
                    m_IsSavingMap = false;
                    Debug.LogError($"Session serialization failed with status {request.status}");
                    AssetsController.PauseResumeVersionChecking?.Invoke(false);
                    yield break;
                }
                
                var worldMap = request.GetWorldMap();
                request.Dispose();
                
                if (File.Exists(localWorldMapFilePath))
                {
                    File.Delete(localWorldMapFilePath);
                }

                try
                {
                    //Debug.Log("Serializing ARWorldMap to byte array...");
                    var data = worldMap.Serialize(Allocator.Temp);
                    var file = File.Open(localWorldMapFilePath, FileMode.Create);
                    //Debug.Log($"ARWorldMap has {data.Length} bytes.");
                    var writer = new BinaryWriter(file);
                    writer.Write(data.ToArray());
                    writer.Close();
                    data.Dispose();
                    worldMap.Dispose();
                } catch (Exception e)
                {
                    WorldAnchorFileSave?.Invoke(false, "Failed to serialize ARWorldMap");
                    Debug.LogError(e);
                    m_IsSavingMap = false;
                    AssetsController.PauseResumeVersionChecking?.Invoke(false);
                    yield break;
                }
                
                
                //Debug.Log($"ARWorldMap written to {localWorldMapFilePath}");
                
                while (!File.Exists(localWorldMapFilePath))
                {
                    yield return null;
                }
                //Debug.Log("Finish Writing ARWorldMap to file");
                _ = UploadToDataSet(arAnchor, closestPlane);
            }

            async Task UploadToDataSet(ARAnchor arAnchor, ARPlane parent)
            {
                dataSetTokenSource?.Cancel();
                dataSetTokenSource = new CancellationTokenSource();

                IAsset unfrozenAsset = null;
                
                if (StreamingModelController.StreamingAsset.Value.Properties.Value.State == AssetState.Frozen)
                {
                    dataSetTokenSource?.Cancel();
                    dataSetTokenSource = new CancellationTokenSource();

                    try
                    {
                        unfrozenAsset =
 await StreamingModelController.StreamingAsset.Value.Asset.CreateUnfrozenVersionAsync(dataSetTokenSource.Token);
                    } catch (Exception e)
                    {
                        WorldAnchorFileSave?.Invoke(false, e.Message);
                        Debug.LogError(e);
                        m_IsSavingMap = false;
                        AssetsController.PauseResumeVersionChecking?.Invoke(false);
                        Destroy(arAnchor);
                        return;
                    }
                }
                else
                {
                    unfrozenAsset = StreamingModelController.StreamingAsset.Value.Asset;
                }
                if(unfrozenAsset == null) return;
                
                dataSetTokenSource?.Cancel();
                dataSetTokenSource = new CancellationTokenSource();

                try
                {
                    await foreach (var dataSet in unfrozenAsset.ListDatasetsAsync(Range.All, dataSetTokenSource.Token))
                    {
                        var datasetProperties = await dataSet.GetPropertiesAsync(CancellationToken.None);
                        if(!string.Equals(datasetProperties.Name, k_DataSetName)) continue;
                        m_ARAnchorMapDataSet = dataSet;
                        break;
                    }
                } catch (Exception e)
                {
                    WorldAnchorFileSave?.Invoke(false, "Failed to get datasets");
                    Debug.LogError(e);
                    m_IsSavingMap = false;
                    AssetsController.PauseResumeVersionChecking?.Invoke(false);
                    Destroy(arAnchor);
                    return;
                }
                    
                if (m_ARAnchorMapDataSet == null)
                {
                    //Debug.Log("No Dataset found, creating a new one");
                    DatasetCreation newDataSet = new DatasetCreation(k_DataSetName);
                    dataSetTokenSource?.Cancel();
                    dataSetTokenSource = new CancellationTokenSource();

                    try
                    {
                        m_ARAnchorMapDataSet =
 await unfrozenAsset.CreateDatasetAsync(newDataSet, dataSetTokenSource.Token);
                    } catch (Exception e)
                    {
                        WorldAnchorFileSave?.Invoke(false, "Failed to create dataset");
                        Debug.LogError(e);
                        m_IsSavingMap = false;
                        AssetsController.PauseResumeVersionChecking?.Invoke(false);
                        Destroy(arAnchor);
                        return;
                    }
                    //Debug.Log("Dataset created");
                }
                
                dataSetTokenSource?.Cancel();
                dataSetTokenSource = new CancellationTokenSource();

                try
                {
                    await foreach (var dataFile in m_ARAnchorMapDataSet.ListFilesAsync(Range.All, dataSetTokenSource.Token))
                    {
                        //Debug.Log("Removing " + dataFile.Descriptor.Path);
                        await m_ARAnchorMapDataSet.RemoveFileAsync(dataFile.Descriptor.Path, CancellationToken.None);
                        //Debug.Log("Removed file");
                    }
                } catch (Exception e)
                {
                    WorldAnchorFileSave?.Invoke(false, "Failed to remove files");
                    Debug.LogError(e);
                    m_IsSavingMap = false;
                    AssetsController.PauseResumeVersionChecking?.Invoke(false);
                    Destroy(arAnchor);
                    return;
                }
                
                dataSetTokenSource?.Cancel();
                dataSetTokenSource = new CancellationTokenSource();
                
                var fileName = Path.GetFileName(localWorldMapFilePath);
                FileCreation fileCreation = new FileCreation(fileName)
                {
                    DisableAutomaticTransformations = true
                };
                //Debug.Log("Uploading ARWorldMap...");
                Stream sourceStream = File.OpenRead(localWorldMapFilePath);
                
                dataSetTokenSource?.Cancel();
                dataSetTokenSource = new CancellationTokenSource();

                try
                {
                    m_WorldMapFile =
 await m_ARAnchorMapDataSet.UploadFileAsync(fileCreation, sourceStream, null, default);
                    //Debug.Log("Uploaded file");
                    if (File.Exists(localWorldMapFilePath))
                    {
                        File.Delete(localWorldMapFilePath);
                    }
                    
                    var simpleTransformValues =
 new SimpleTransformValues(arAnchor, parent.transform, parent.trackableId.ToString());
                    var valueInJson = JsonConvert.SerializeObject(simpleTransformValues);

                    if (!await HasMetaDataField(k_MetaDataKey))
                    {
                        var orgID = unfrozenAsset.Descriptor.OrganizationId;
                        var fieldCreation = new FieldDefinitionCreation()
                        {
                            Key = k_MetaDataKey,
                            Type = FieldDefinitionType.Text,
                            DisplayName = k_MetaDataKey
                        };
                        
                        dataSetTokenSource?.Cancel();
                        dataSetTokenSource = new CancellationTokenSource();
                        //Debug.Log("Creating Field Definition");
                        await m_AssetRepository.CreateFieldDefinitionAsync(orgID, fieldCreation, dataSetTokenSource.Token);
                        //Debug.Log("Created Field Definition");
                    }
                    
                    dataSetTokenSource?.Cancel();
                    dataSetTokenSource = new CancellationTokenSource();
                    StringMetadata metadataValue = new StringMetadata(valueInJson);
                    
                    //Debug.Log("Adding metadata to file");

                    try
                    {
                        await unfrozenAsset.Metadata.AddOrUpdateAsync(k_MetaDataKey, metadataValue, dataSetTokenSource.Token);
                    } catch (Exception e)
                    {
                        WorldAnchorFileSave?.Invoke(false, "Failed to add metadata");
                        Debug.LogError(e);
                        m_IsSavingMap = false;
                        AssetsController.PauseResumeVersionChecking?.Invoke(false);
                        Destroy(arAnchor);
                        return;
                    }
                    
                    //Debug.Log("Added metadata to file");
                    Destroy(arAnchor);
                    
                    WorldAnchorFileSave?.Invoke(true, string.Empty);
                    m_IsSavingMap = false;

                    try
                    {
                        var assetFreeze = new AssetFreeze("Update AR Anchor File")
                        {
                            Operation = AssetFreezeOperation.CancelTransformations
                        };
                        await unfrozenAsset.FreezeAsync(assetFreeze, CancellationToken.None);
                        //Debug.Log(sequenceNumber);
                        //Debug.Log("Saved ARWorldMap");
                        //Delay half a second to allow the asset to be refresh on server
                        bool updatedAsset = false;
                        while (!updatedAsset)
                        {
                            float elapsed = 0f;
                            while (elapsed < 0.5f)
                            {
                                await Task.Yield();
                                elapsed += Time.deltaTime;
                            }
                            dataSetTokenSource?.Cancel();
                            dataSetTokenSource = new CancellationTokenSource();
                            var latestVersion = await 
                                AssetsController.SelectedAsset.Value.Asset.WithLatestVersionAsync(dataSetTokenSource
                                    .Token);
                            dataSetTokenSource?.Cancel();
                            dataSetTokenSource = new CancellationTokenSource();
                            var property = await latestVersion.GetPropertiesAsync(dataSetTokenSource.Token);

                            if (property.FrozenSequenceNumber == AssetsController.SelectedAsset.Value.Properties.Value
                                    .FrozenSequenceNumber)
                            {
                                continue;
                            }
                            
                            var assetInfo = new AssetInfo()
                            {
                                Asset = latestVersion,
                                Properties = property
                            };
                            StreamingModelController.StreamingAsset = assetInfo;
                            AssetsController.AssetSelected?.Invoke(assetInfo);
                            updatedAsset = true;
                        }
                    }
                    catch (Exception e)
                    {
                        WorldAnchorFileSave?.Invoke(false, "Failed to freeze asset");
                        AssetsController.PauseResumeVersionChecking?.Invoke(false);
                        Debug.LogError(e);
                    }
                } catch (Exception e)
                {
                    WorldAnchorFileSave?.Invoke(false, "Failed to save file");
                    AssetsController.PauseResumeVersionChecking?.Invoke(false);
                    Debug.LogError(e);
                }
            }
            
            async Task<bool> HasMetaDataField(string key)
            {
                dataSetTokenSource?.Cancel();
                dataSetTokenSource = new CancellationTokenSource();
                
                var orgID = StreamingModelController.StreamingAsset.Value.Asset.Descriptor.OrganizationId;
                await foreach (var field in m_AssetRepository.ListFieldDefinitionsAsync(orgID, Range.All, dataSetTokenSource.Token))
                {
                    if (string.Equals(field.Descriptor.FieldKey, key))
                    {
                        return true;
                    }
                }

                return false;
            }
#endif
        }
        
        public void LoadSpatialAnchor()
        {
#if UNITY_IOS && !UNITY_EDITOR
            _ = LoadWorldMapFile();
            
            return;

            async Task LoadWorldMapFile()
            {
                if (m_WorldMapFile == null)
                {
                    Debug.LogError("No world map file found");
                    LoadMapError?.Invoke("No ARWorldMap was found");
                    return;
                }

                if (File.Exists(localWorldMapFilePath))
                {
                    File.Delete(localWorldMapFilePath);
                }
                Debug.Log("Downloading ARWorldMap to local storage...");
                var destinationPath = Path.Combine(Application.persistentDataPath, m_WorldMapFile.Descriptor.Path);
            
                dataSetTokenSource?.Cancel();
                dataSetTokenSource = new CancellationTokenSource();
                var fileMetadata = StreamingModelController.StreamingAsset.Value.Asset.Metadata.Query().ExecuteAsync(dataSetTokenSource.Token);
                MetadataValue metadataValue = null;
                await foreach (var metadata in fileMetadata)
                {
                    //Debug.Log("Metadata " + metadata.Key + " " + metadata.Value + " " + metadata.Value.GetType());
                    if(!string.Equals(metadata.Key, k_MetaDataKey)) return;
                    metadataValue = metadata.Value;
                    break;
                }

                if (metadataValue == null)
                {
                    LoadMapError?.Invoke("No metadata found");
                    Debug.LogError("No metadata found");
                    return;
                }
                dataSetTokenSource?.Cancel();
                dataSetTokenSource = new CancellationTokenSource();
                
                //Debug.Log(m_TargetTransformValues.Scale);
                await using var destination = File.OpenWrite(destinationPath);
                //Debug.Log("Downloading ARWorldMap...");
                
                await m_WorldMapFile.DownloadAsync(destination, null, dataSetTokenSource.Token);
                destination.Close();
                
                StartCoroutine(LoadMapFromLocalStorage(metadataValue));
            }

            IEnumerator LoadMapFromLocalStorage(MetadataValue metadataValue)
            {
                var sessionSubsystem = (ARKitSessionSubsystem)ARSession.subsystem;
                if(sessionSubsystem == null)
                {
                    LoadMapError?.Invoke("No ARWorldMap was found");
                    Debug.LogError("No session subsystem available. Could not load.");
                    yield break;
                }
                FileStream file;
                try
                {
                    file = File.Open(localWorldMapFilePath, FileMode.Open);
                }
                catch (FileNotFoundException)
                {
                    LoadMapError?.Invoke("No ARWorldMap was found");
                    Debug.LogError("No ARWorldMap was found. Make sure to save the ARWorldMap before attempting to load it.");
                    yield break;
                }
                
                const int bytesPerFrame = 1024 * 10;
                var bytesRemaining = file.Length;
                var binaryReader = new BinaryReader(file);
                var allBytes = new List<byte>();
                while (bytesRemaining > 0)
                {
                    var bytes = binaryReader.ReadBytes(bytesPerFrame);
                    allBytes.AddRange(bytes);
                    bytesRemaining -= bytesPerFrame;
                    yield return null;
                }
            
                var data = new NativeArray<byte>(allBytes.Count, Allocator.Temp);
                data.CopyFrom(allBytes.ToArray());
            
                if (ARWorldMap.TryDeserialize(data, out ARWorldMap worldMap))
                    data.Dispose();
            
                if (!worldMap.valid)
                {
                    LoadMapError?.Invoke("Data is not a valid ARWorldMap.");
                    Debug.LogError("Data is not a valid ARWorldMap.");
                    yield break;
                }
            
                Debug.Log("Apply ARWorldMap to current session.");
                sessionSubsystem.ApplyWorldMap(worldMap);
                m_TargetTransformValues = JsonConvert.DeserializeObject<SimpleTransformValues>(metadataValue.ToString());
                file.Close();
                File.Delete(localWorldMapFilePath);
            }
#endif
        }

        public async Task CheckIfWorldMapExists()
        {
            dataSetTokenSource?.Cancel();
            dataSetTokenSource = new CancellationTokenSource();
                
            await foreach(var dataset in StreamingModelController.StreamingAsset.Value.Asset.ListDatasetsAsync(Range.All, dataSetTokenSource.Token))
            {
                var properties = await dataset.GetPropertiesAsync(CancellationToken.None);
                if(!string.Equals(properties.Name, k_DataSetName)) continue;
                m_ARAnchorMapDataSet = dataset;
                break;
            }
                
            if (m_ARAnchorMapDataSet == null)
            {
                WorldAnchorFileLoad?.Invoke(false);
                return;
            }
                
            dataSetTokenSource?.Cancel();
            dataSetTokenSource = new CancellationTokenSource();
            await foreach (var dataFile in m_ARAnchorMapDataSet.ListFilesAsync(Range.All, dataSetTokenSource.Token))
            {
                if (!string.Equals(Path.GetExtension(dataFile.Descriptor.Path), k_WorldMapFileFormat)) continue;
                m_WorldMapFile = dataFile;
                isWorldMapFound = true;
                WorldAnchorFileLoad?.Invoke(true);
#if UNITY_IOS && !UNITY_EDITOR
                LoadSpatialAnchor();
#endif
                return;
            }
            WorldAnchorFileLoad?.Invoke(false);
        }
    }
}
