// Copyright (c) 2022-2025 Weihan Li. All rights reserved.
// Licensed under the Apache license version 2.0 http://www.apache.org/licenses/LICENSE-2.0

using ReferenceResolver;

namespace UnitTest;

public class ReferenceResolverFactoryTest
{
    [Theory]
    [InlineData(ReferenceType.FrameworkReference)]
    [InlineData(ReferenceType.LocalFile)]
    [InlineData(ReferenceType.LocalFolder)]
    [InlineData(ReferenceType.NuGetPackage)]
    public void GetResolverTest(ReferenceType referenceType)
    {
        var resolver = new ReferenceResolverFactory(DependencyResolver.Current)
            .GetResolver(referenceType);
        Assert.NotNull(resolver);
        Assert.Equal(referenceType, resolver.ReferenceType);
    }
}
