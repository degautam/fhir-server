// -------------------------------------------------------------------------------------------------
// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License (MIT). See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.Health.Fhir.Core.Features.Security;
using Microsoft.Health.Fhir.Tests.Common;
using Microsoft.Health.Test.Utilities;
using Xunit;

namespace Microsoft.Health.Fhir.Core.UnitTests.Features.Security
{
    [Trait(Traits.OwningTeam, OwningTeam.Fhir)]
    [Trait(Traits.Category, Categories.Security)]
    [Trait(Traits.Category, Categories.KeycloakAuthentication)]
    public class EntraIdAuthorityTests
    {
        [Theory]
        [InlineData("https://login.microsoftonline.com/00000000-0000-0000-0000-000000000001")]
        [InlineData("https://login.microsoftonline.com/00000000-0000-0000-0000-000000000001/v2.0")]
        [InlineData("https://login.microsoftonline.com/00000000-0000-0000-0000-000000000001/v2.0/")]
        [InlineData("https://LOGIN.MICROSOFTONLINE.COM/tenant")]
        [InlineData("https://sts.windows.net/00000000-0000-0000-0000-000000000001/")]
        [InlineData("https://login.microsoftonline.us/tenant")]
        [InlineData("https://login.chinacloudapi.cn/tenant")]
        [InlineData("https://contoso.ciamlogin.com/tenant")]
        [InlineData("https://entra.baseline.test/00000000-0000-0000-0000-0000000000a1/v2.0")]
        public void GivenAnEntraIdAuthority_WhenChecked_ThenItIsRecognized(string authority)
        {
            Assert.True(EntraIdAuthority.IsEntraIdAuthority(authority));
        }

        [Theory]
        [InlineData("https://keycloak.baseline.test/realms/fhir")]
        [InlineData("https://keycloak.baseline.test/realms/fhir/")]
        [InlineData("https://keycloak.site.test:8443/auth/realms/fhir")]
        [InlineData("https://inprochost")]
        [InlineData("https://localhost:44348")]
        [InlineData("https://login.microsoftonline.com.attacker.test/tenant")]
        [InlineData("https://keycloak.baseline.test/realms/v2.0x")]
        [InlineData("not-a-uri")]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        public void GivenAnAuthorityThatIsNotEntraId_WhenChecked_ThenItIsNotRecognized(string authority)
        {
            Assert.False(EntraIdAuthority.IsEntraIdAuthority(authority));
        }
    }
}
