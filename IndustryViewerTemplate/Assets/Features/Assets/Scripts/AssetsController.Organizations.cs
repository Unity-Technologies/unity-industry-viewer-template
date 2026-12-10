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
#region IOrganization

        private void OnOrganizationSelected(IOrganization organization)
        {
            if (gameObject.scene == SceneManager.GetActiveScene())
            {
                SelectedOrganization = organization;
                AssetDeselected.Invoke();
            }
        }

        private void OnRequestOrganizations(Action<List<IOrganization>> callback)
        {
            _ = GetOrganizations(callback);
        }
        
        /// <summary>
        /// Retrieves all organizations and invokes the OrganizationsLoaded event with the list of organizations.
        /// If not in guest mode, it fetches the organizations from the repository asynchronously.
        /// If in guest mode, it adds the service account organization to the list.
        /// </summary>
        private async Task GetOrganizations(Action<List<IOrganization>> callback)
        {
            m_AllOrganizations ??= new List<IOrganization>();
            m_AllOrganizations?.Clear();

            if (!IdentityController.GuestMode)
            {
                m_OrganizationCancellationTokenSource?.Cancel();
                m_OrganizationCancellationTokenSource = new CancellationTokenSource();
            
                var organizationsAsyncEnumerable = m_OrganizationRepository.ListOrganizationsAsync(Range.All, m_OrganizationCancellationTokenSource.Token);
                await foreach (var organization in organizationsAsyncEnumerable)
                {
                    if(m_AllOrganizations.Any(x => x.Id == organization.Id)) continue;
                    m_AllOrganizations.Add(organization);
                }
            }
            else
            {
                m_AllOrganizations.Add(ServiceAccountOrganization);
            }
            callback?.Invoke(m_AllOrganizations);
        }

#endregion
    }
}
