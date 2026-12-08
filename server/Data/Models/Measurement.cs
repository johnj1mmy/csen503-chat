namespace ChatServer.Data.Models;

public class Measurement
{
    public long AtMs { get; set; }
    public string User { get; set; } = "";
    public string Label { get; set; } = "";        // e.g. "near hotspot, 1 m"
    public string Transport { get; set; } = "";    // HTTP or HTTPS
    public int MessageBytes { get; set; }
    public int ConnectedClients { get; set; }
    public List<double> SamplesMs { get; set; } = new();
}
