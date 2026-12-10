using System;
using System.Collections.Generic;
using System.IO;
using Unity.AppUI.UI;
using System.Linq;
using Unity.Cloud.Collaboration;
using Unity.Industry.Viewer.Shared;
using UnityEngine.UIElements;
using Unity.AppUI.Core;
using System.Text.RegularExpressions;
using UnityEngine;
using Unity.Cloud.Common;
using Unity.Industry.Viewer.Assets;
using Unity.Cloud.Identity;
using System.Threading.Tasks;
using System.Threading;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace Unity.Industry.Viewer.Collaboration
{
    public static partial class CollaborationUIUtility
    {
        public static async Task<string> GetMemberName(OrganizationId orgId, string userId)
        {
            await GetOrgMembers(orgId);

            if (m_OrganizationMembers == null) return string.Empty;
            if (m_OrganizationMembers.TryGetValue(orgId, out var members))
            {
                var member = members.FirstOrDefault(x => string.Equals(x.UserId.ToString(), userId));
                if (member != null)
                {
                    return member.Name;
                }
            }
            return string.Empty;
        }
        
        // Single-flight, cached-per-org member fetch: concurrent callers await the SAME
        // in-flight task (no polling loop, no cross-org blocking — a fetch for one org
        // never delays lookups for another), an org that is already loaded returns
        // immediately, and a finished fetch removes itself so a failed one is simply
        // retried by the next caller instead of wedging the feature.
        private static Task GetOrgMembers(OrganizationId orgId)
        {
            if (orgId == OrganizationId.None) return Task.CompletedTask;
            m_OrganizationMembers ??= new Dictionary<OrganizationId, List<IUserInfo>>();
            if (m_OrganizationMembers.ContainsKey(orgId)) return Task.CompletedTask;
            m_MemberFetches ??= new Dictionary<OrganizationId, Task>();
            if (m_MemberFetches.TryGetValue(orgId, out var inFlight)) return inFlight;

            var fetch = FetchOrgMembers(orgId);
            if (!fetch.IsCompleted)
            {
                m_MemberFetches[orgId] = fetch;
            }
            return fetch;
        }

        private static async Task FetchOrgMembers(OrganizationId orgId)
        {
            try
            {
                if (m_AllOrganizations == null || !m_AllOrganizations.TryGetValue(orgId, out var organization)) return;
                var members = new List<IUserInfo>();
                await foreach (var member in organization.ListMembersAsync(Range.All, CancellationToken.None))
                {
                    members.Add(member);
                }
                m_OrganizationMembers[orgId] = members;
            }
            finally
            {
                m_MemberFetches?.Remove(orgId);
            }
        }
        
        private static List<IUserInfo> ReturnSuggestedNames(OrganizationId organizationId, string searchName)
        {
            if (m_OrganizationMembers != null && m_OrganizationMembers.TryGetValue(organizationId, out var members))
            {
                var ids = m_OrganizationMembers[organizationId];
                if (ids.Count == 0) return null;
                var users = members.Where(x => x.Name.Contains(searchName, StringComparison.OrdinalIgnoreCase));
                var firstTenName = users.Take(Mathf.Min(10, users.Count())).ToList();
                return firstTenName;
            }
            return null;
        }
        
        public static void OnOrganizationsLoaded(List<IOrganization> list)
        {
            m_AllOrganizations ??= new Dictionary<OrganizationId, IOrganization>();
            m_AllOrganizations.Clear();
            foreach (var org in list)
            {
                m_AllOrganizations.Add(org.Id, org);
            }
        }
    }
}
