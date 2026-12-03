using System.Windows;

namespace LocalPhotoEditor.Desktop;

public enum DustConfidenceTier
{
    Low,
    Medium,
    High
}

public sealed record DustCandidate(
    double X,
    double Y,
    double Radius,
    double Score,
    double CloneX,
    double CloneY,
    DustConfidenceTier ConfidenceTier)
{
    public double ConfidenceScore => ConfidenceTier switch
    {
        DustConfidenceTier.High => 1d,
        DustConfidenceTier.Medium => 0.6d,
        _ => 0.3d
    };
}

public sealed record DustScanSummary(int High, int Medium, int Low)
{
    public int Total => High + Medium + Low;

    public static DustScanSummary Empty => new(0, 0, 0);

    public string FormatReviewText()
    {
        if (Total == 0)
            return "No dust candidates were found. Try a higher sensitivity or scan a different area.";

        return $"Found {Total} dust candidate(s): High {High}, Medium {Medium}, Low {Low}. Review before healing.";
    }
}

public static class DustDetectionService
{
    public static (IReadOnlyList<DustCandidate> Candidates, DustScanSummary Summary) Detect(
        byte[] bgra,
        int width,
        int height,
        double sourceToPreview,
        double detectionStrength,
        double skyScanHeightPercent = 100,
        byte[]? scanMask = null)
    {
        if (scanMask is not null && scanMask.Length != width * height)
            throw new ArgumentException("The sky selection must match the scanned image dimensions.", nameof(scanMask));
        var skyScanHeight = scanMask is null
            ? Math.Clamp((int)Math.Round(height * Math.Clamp(skyScanHeightPercent, 0, 100) / 100), 0, height)
            : height;
        var gray = new byte[width * height];
        var pixelIndex = 0;
        for (var i = 0; i < bgra.Length; i += 4)
        {
            gray[pixelIndex] = Clamp(bgra[i + 2] * .2126 + bgra[i + 1] * .7152 + bgra[i] * .0722);
            pixelIndex++;
        }

        var threshold = 20 - detectionStrength * 1.55;
        var accepted = new List<(int x, int y, double score, int radius)>();
        var spotScales = new[]
        {
            (inner: 2, outer: 4, radius: 2),
            (inner: 3, outer: 6, radius: 3),
            (inner: 5, outer: 9, radius: 5)
        };

        for (var y = 11; y < Math.Min(height - 11, skyScanHeight); y += 2)
        for (var x = 11; x < width - 11; x += 2)
        {
            var cx = x;
            var cy = y;
            var center = gray[y * width + x];
            for (var yy = -1; yy <= 1; yy++)
            for (var xx = -1; xx <= 1; xx++)
            {
                var value = gray[(y + yy) * width + x + xx];
                if (value < center)
                {
                    center = value;
                    cx = x + xx;
                    cy = y + yy;
                }
            }

            var strongestScore = double.MinValue;
            var radius = 0;
            var range = 0;
            var deviation = 0d;
            foreach (var scale in spotScales)
            {
                var sum = 0d;
                var sumSquared = 0d;
                var count = 0;
                var max = 0;
                var min = 255;
                for (var yy = -scale.outer; yy <= scale.outer; yy++)
                for (var xx = -scale.outer; xx <= scale.outer; xx++)
                {
                    var d2 = xx * xx + yy * yy;
                    if (d2 < scale.inner * scale.inner || d2 > scale.outer * scale.outer) continue;
                    var v = gray[(cy + yy) * width + cx + xx];
                    sum += v;
                    sumSquared += v * v;
                    count++;
                    max = Math.Max(max, v);
                    min = Math.Min(min, v);
                }

                var mean = sum / Math.Max(1, count);
                var score = mean - center;
                var textureDeviation = Math.Sqrt(Math.Max(0, sumSquared / Math.Max(1, count) - mean * mean));
                if (score > strongestScore)
                {
                    strongestScore = score;
                    radius = scale.radius;
                    range = max - min;
                    deviation = textureDeviation;
                }
            }

            var minimumScore = threshold * (scanMask is null ? .78 : .68);
            var maximumRange = scanMask is null ? 52 : 65;
            var maximumDeviation = scanMask is null ? 16 : 20;
            if (cy >= skyScanHeight || scanMask is not null && scanMask[cy * width + cx] == 0
                || strongestScore < minimumScore || range > maximumRange || deviation > maximumDeviation) continue;
            radius = Math.Max(radius, Math.Clamp(2 + (int)(strongestScore / 22), 2, 5));
            if (accepted.Any(p => Math.Abs(p.x - cx) < radius * 2 && Math.Abs(p.y - cy) < radius * 2)) continue;
            accepted.Add((cx, cy, strongestScore, radius));
        }

        var candidates = accepted.OrderByDescending(p => p.score).Take(800).ToList();
        var result = new List<DustCandidate>();
        foreach (var p in candidates)
        {
            var clone = FindClonePatch(bgra, gray, width, height, p.x, p.y, p.radius, candidates, skyScanHeight, scanMask);
            if (clone is null) continue;

            var score = p.score;
            var confidence = ComputeConfidence(score, detectionStrength);
            result.Add(new DustCandidate(
                p.x / sourceToPreview,
                p.y / sourceToPreview,
                p.radius / sourceToPreview,
                score,
                clone.Value.X / sourceToPreview,
                clone.Value.Y / sourceToPreview,
                confidence));
        }

        var summary = new DustScanSummary(
            result.Count(candidate => candidate.ConfidenceTier == DustConfidenceTier.High),
            result.Count(candidate => candidate.ConfidenceTier == DustConfidenceTier.Medium),
            result.Count(candidate => candidate.ConfidenceTier == DustConfidenceTier.Low));

        return (result, summary);
    }

    public static Point? FindManualClonePoint(byte[] bgra, int width, int height, int x, int y, int radius)
    {
        if (width <= 0 || height <= 0 || bgra.Length != width * height * 4)
            throw new ArgumentException("The pixel buffer must be BGRA and match the supplied dimensions.", nameof(bgra));
        if (x < 0 || y < 0 || x >= width || y >= height)
            throw new ArgumentOutOfRangeException(nameof(x), "The manual spot must be inside the image.");

        var gray = new byte[width * height];
        for (var i = 0; i < gray.Length; i++)
        {
            var pixel = i * 4;
            gray[i] = Clamp(bgra[pixel + 2] * .2126 + bgra[pixel + 1] * .7152 + bgra[pixel] * .0722);
        }

        return FindClonePatch(bgra, gray, width, height, x, y, Math.Max(2, radius), [], height, null);
    }

    private static DustConfidenceTier ComputeConfidence(double score, double detectionStrength)
    {
        var baseThreshold = 20 - detectionStrength * 1.55;
        var normalized = score / Math.Max(baseThreshold, 1d);
        if (normalized >= 1.8d) return DustConfidenceTier.High;
        if (normalized >= 1.25d) return DustConfidenceTier.Medium;
        return DustConfidenceTier.Low;
    }

    private static Point? FindClonePatch(
        byte[] bgra,
        byte[] gray,
        int w,
        int h,
        int x,
        int y,
        int radius,
        IReadOnlyList<(int x, int y, double score, int radius)> candidates,
        int skyScanHeight,
        byte[]? scanMask)
    {
        var inner2 = radius * radius * 4;
        var outer2 = radius * radius * 9;
        var targetSamples = GetPatchStats(bgra, gray, w, h, x, y, inner2, outer2, scanMask);
        if (targetSamples.Count == 0) return null;

        Point? best = null;
        var bestScore = double.MaxValue;
        var directions = new[]
        {
            (-1d, 0d),
            (1d, 0d),
            (0d, -1d),
            (0d, 1d),
            (-.707d, -.707d),
            (.707d, -.707d),
            (-.707d, .707d),
            (.707d, .707d)
        };

        foreach (var distanceMultiplier in new[] { 4, 6, 8 })
        foreach (var direction in directions)
        {
            var dx = direction.Item1;
            var dy = direction.Item2;
            var cx = x + (int)Math.Round(dx * radius * distanceMultiplier);
            var cy = y + (int)Math.Round(dy * radius * distanceMultiplier);
            if (cx < radius * 3 || cy < radius * 3 || cx >= w - radius * 3 || cy >= h - radius * 3
                || cy >= skyScanHeight - radius * 3) continue;
            if (scanMask is not null && scanMask[cy * w + cx] == 0) continue;
            if (candidates.Any(p => (p.x - cx) * (p.x - cx) + (p.y - cy) * (p.y - cy) < radius * radius * 9)) continue;

            var sample = GetPatchStats(bgra, gray, w, h, cx, cy, inner2, outer2, scanMask);
            if (sample.Count == 0) continue;

            var score = Math.Abs(targetSamples.MeanR - sample.MeanR) * .35
                + Math.Abs(targetSamples.MeanG - sample.MeanG) * .45
                + Math.Abs(targetSamples.MeanB - sample.MeanB) * .20
                + Math.Abs(targetSamples.GrayDeviation - sample.GrayDeviation) * .55;

            if (score < bestScore)
            {
                bestScore = score;
                best = new Point(cx, cy);
            }
        }

        return best;
    }

    private readonly record struct PatchStats(int Count, double MeanR, double MeanG, double MeanB, double GrayDeviation);

    private static PatchStats GetPatchStats(
        byte[] bgra,
        byte[] gray,
        int w,
        int h,
        int cx,
        int cy,
        int innerRadiusSquared,
        int outerRadiusSquared,
        byte[]? regionMask = null)
    {
        long r = 0, g = 0, b = 0, graySum = 0, graySquaredSum = 0;
        var count = 0;
        var outerRadius = (int)Math.Ceiling(Math.Sqrt(outerRadiusSquared));

        for (var yy = -outerRadius; yy <= outerRadius; yy++)
        for (var xx = -outerRadius; xx <= outerRadius; xx++)
        {
            var distanceSquared = xx * xx + yy * yy;
            var px = cx + xx;
            var py = cy + yy;
            if (distanceSquared < innerRadiusSquared || distanceSquared > outerRadiusSquared || px < 0 || py < 0 || px >= w || py >= h) continue;

            var pixel = py * w + px;
            if (regionMask is not null && regionMask[pixel] == 0) continue;
            var i = pixel * 4;
            r += bgra[i + 2];
            g += bgra[i + 1];
            b += bgra[i];

            var value = gray[pixel];
            graySum += value;
            graySquaredSum += value * value;
            count++;
        }

        if (count == 0) return default;

        var meanGray = graySum / (double)count;
        var variance = Math.Max(0, graySquaredSum / (double)count - meanGray * meanGray);
        return new PatchStats(count, r / (double)count, g / (double)count, b / (double)count, Math.Sqrt(variance));
    }

    private static byte Clamp(double value) => (byte)Math.Clamp((int)Math.Round(value), 0, 255);
}
