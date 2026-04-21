namespace Ex07.DTOs;

public class ErrorResponseDto
{
    public string Note { get; set; } =   string.Empty;
    public string ErrorCode { get; set; } =   string.Empty;
    public DateTime ErrorTime { get; set; } =   DateTime.Now;
    
    
    public ErrorResponseDto(string note)
    {
        Note = note;
    }
}