using WeatherPlanner.Core.Models;

namespace WeatherPlanner.DataSources.RegionGeometry;

public static class RegionGeometryCellAssignmentHelper
{
    public static void ApplyAssignments(RegionalGridSlice slice, ResolvedRegionGeometry geometry)
    {
        var members = geometry.Members
            .Where(static member => member.HasCoordinate || member.HasWindow)
            .ToList();
        if (members.Count == 0)
        {
            return;
        }

        foreach (var cell in slice.Cells)
        {
            var assignment = ResolveAssignment(cell, members);
            if (assignment.Member is null)
            {
                continue;
            }

            cell.SubregionName = assignment.Member.Name;
            cell.SubregionCode = assignment.Member.Code;
            cell.Metadata["regionGeometryAssignment"] = geometry.Strategy;
            cell.Metadata["regionGeometryAssignmentMethod"] = assignment.Method;
            if (!string.IsNullOrWhiteSpace(assignment.Member.MemberType))
            {
                cell.Metadata["subregionMemberType"] = assignment.Member.MemberType;
            }
        }
    }

    private static (ResolvedRegionGeometryMember? Member, string Method) ResolveAssignment(
        RegionalGridCell cell,
        IReadOnlyList<ResolvedRegionGeometryMember> members)
    {
        var containing = members
            .Where(member => member.HasWindow && Contains(member.Window, cell.Latitude, cell.Longitude))
            .OrderBy(ComputeWindowArea)
            .ThenBy(member => member.HasCoordinate
                ? GetDistanceScore(cell.Latitude, cell.Longitude, member.Latitude, member.Longitude)
                : double.MaxValue)
            .FirstOrDefault();
        if (containing is not null)
        {
            return (containing, "member_window");
        }

        var nearest = members
            .Where(static member => member.HasCoordinate)
            .OrderBy(member => GetDistanceScore(cell.Latitude, cell.Longitude, member.Latitude, member.Longitude))
            .FirstOrDefault();
        return nearest is null ? (null, string.Empty) : (nearest, "nearest_member");
    }

    private static bool Contains(RegionalBoundingBox window, double latitude, double longitude)
    {
        return latitude >= window.MinLatitude
            && latitude <= window.MaxLatitude
            && longitude >= window.MinLongitude
            && longitude <= window.MaxLongitude;
    }

    private static double ComputeWindowArea(ResolvedRegionGeometryMember member)
    {
        if (!member.HasWindow)
        {
            return double.MaxValue;
        }

        return Math.Abs((member.Window.MaxLatitude - member.Window.MinLatitude) * (member.Window.MaxLongitude - member.Window.MinLongitude));
    }

    private static double GetDistanceScore(double latitude1, double longitude1, double latitude2, double longitude2)
    {
        var latitudeDelta = latitude1 - latitude2;
        var longitudeDelta = longitude1 - longitude2;
        return latitudeDelta * latitudeDelta + longitudeDelta * longitudeDelta;
    }
}
