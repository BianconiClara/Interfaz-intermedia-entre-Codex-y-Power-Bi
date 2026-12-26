namespace PowerBI.IA.Models;

public sealed record ClientFileFolder(string Name, string FullPath);

public sealed record ClientFileEntry(string Name, string FullPath, string RelativePath, bool IsFolder, long Size, DateTime Modified);
public sealed record ClientLinkedFile(ClientFileEntry File, Guid ReportId, string Origin);
