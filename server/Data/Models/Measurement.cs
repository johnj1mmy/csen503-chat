namespace ChatServer.Data.Models;

public class Measurement
{
    public long AtMs { get; set; }
    public string User { get; set; } = "";
    public string Label { get; set; } = "";
    public string Transport { get; set; } = "";
    public int MessageBytes { get; set; }
    public int ConnectedClients { get; set; }
    public List<double> SamplesMs { get; set; } = new();
}
