using Ex07.DTOs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace Ex07.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AppointmentsController : ControllerBase
    {
        private readonly IConfiguration _configuration;

        public AppointmentsController(IConfiguration configuration)
        {
            _configuration = configuration;
        }
        [HttpGet]
        public async Task<IActionResult> GetAppointments(string? status,  string? patientLastName)
        {
            await using var con = new SqlConnection(_configuration.GetConnectionString("DefaultConnection"));
            string sql = @"
                SELECT a.IdAppointment, a.AppointmentDate, a.Status, a.Reason, p.FirstName + N' ' + p.LastName AS PatientFullName, p.Email AS PatientEmail
                FROM dbo.Appointments a
                JOIN dbo.Patients p ON p.IdPatient = a.IdPatient
                WHERE (@Status IS NULL OR a.Status = @Status)
                AND (@PatientLastName IS NULL OR p.LastName = @PatientLastName)
                ORDER BY a.AppointmentDate";
            
            await using var com = new SqlCommand(sql);
            com.Connection = con;
            
            com.Parameters.AddWithValue("@Status", (object?)status ?? DBNull.Value);
            com.Parameters.AddWithValue("@PatientLastName", (object?)patientLastName ?? DBNull.Value);
            
            await con.OpenAsync();
            SqlDataReader reader = await com.ExecuteReaderAsync();

            var result = new List<AppointmentListDto>();
            while (await reader.ReadAsync())
            {
                var appointment = new AppointmentListDto();
                appointment.IdAppointment = (int)reader["IdAppointment"];
                appointment.AppointmentDate = (DateTime)reader["AppointmentDate"];
                appointment.Status = (string)reader["Status"];
                appointment.Reason = (string)reader["Reason"];
                appointment.PatientFullName = (string)reader["PatientFullName"];
                appointment.PatientEmail = (string)reader["PatientEmail"];
                
                result.Add(appointment);
            }
            return Ok(result);
        }

        [HttpGet("{idAppointment:int}")]
        public async Task<IActionResult> GetAppointmentDetails(int idAppointment)
        {
            await using var con = new SqlConnection(_configuration.GetConnectionString("DefaultConnection"));
            string sql = @"
               SELECT p.Email AS PatientEmail, p.PhoneNumber AS PatientPhoneNumber, 
                      d.LicenseNumber AS DoctorLicenseNumber, a.InternalNotes, a.CreatedAt
               FROM dbo.Appointments a
               JOIN dbo.Patients p ON p.IdPatient = a.IdPatient
               JOIN dbo.Doctors d ON d.IdDoctor = a.IdDoctor
               WHERE a.IdAppointment = @idAppointment";
                
                await using var com = new SqlCommand(sql);
                com.Connection = con;
                
                com.Parameters.AddWithValue("@idAppointment", idAppointment);
                
                await con.OpenAsync();
                SqlDataReader reader = await com.ExecuteReaderAsync();
                
                if(await reader.ReadAsync())
                {
                    var appointment = new AppointmentDetailsDto();
                    {
                        appointment.PatientEmail = (string)reader["PatientEmail"];
                        appointment.PatientPhoneNumber = (string)reader["PatientPhoneNumber"];
                        appointment.DoctorLicenseNumber = (string)reader["DoctorLicenseNumber"];
                        appointment.InternalNotes = reader["InternalNotes"] == DBNull.Value ? string.Empty : reader["InternalNotes"].ToString();
                        appointment.CreatedAt = (DateTime)reader["CreatedAt"];
                    }
                    return Ok(appointment);

                }
                return NotFound(new ErrorResponseDto($"Wizyta o id {idAppointment} nie została znaleziona"));
        }

        [HttpPost]
        public async Task<IActionResult> CreateAppointment(CreateAppointmentRequestDto request)
        {
            await using var con = new SqlConnection(_configuration.GetConnectionString("DefaultConnection"));
            await con.OpenAsync();
            
            if (request.AppointmentDate < DateTime.Now)
            {
                return BadRequest(new ErrorResponseDto("Data wizyty nie może być w przeszłości"));
            }
            
            if (string.IsNullOrEmpty(request.Reason) || request.Reason.Length > 250)
            {
                return BadRequest(
                    new ErrorResponseDto("Opis wizyty nie może być pusty oraz może mieć maksymalnei 250 znaków"));
            }
            
            string isActive = @"SELECT
                (SELECT COUNT(*) FROM Patients WHERE IdPatient = @PatientId AND IsActive = 1) AS PatientActive,
                (SELECT COUNT(*) FROM Doctors WHERE IdDoctor = @DoctorId AND IsActive = 1) AS DoctorActive";
            await using var comActive = new SqlCommand(isActive, con);
            comActive.Parameters.AddWithValue("@PatientId", request.PatientId);
            comActive.Parameters.AddWithValue("@DoctorId", request.DoctorId);
            
            await using (var reader = await comActive.ExecuteReaderAsync())
            {
                if (await reader.ReadAsync())
                {
                    int patientActive = (int)reader["PatientActive"];
                    int doctorActive = (int)reader["DoctorActive"];

                    if (patientActive == 0)
                    {
                        return BadRequest(new ErrorResponseDto("Pacjent nie istnieje lub jest nieaktywny."));
                    }

                    if (doctorActive == 0)
                    {
                        return BadRequest(new ErrorResponseDto("Doktor nie istnieje lub jest nieaktywny."));
                    }
                }
            }

            string sql = @"SELECT COUNT(*) 
                            FROM Appointments a
                            WHERE IdDoctor = @DoctorId AND DATEDIFF(second, AppointmentDate, @AppointmentDate) < 60";
            await using var com = new SqlCommand(sql,con);
            
            com.Parameters.AddWithValue("@DoctorId", request.DoctorId);
            com.Parameters.AddWithValue("@AppointmentDate", request.AppointmentDate);
            
            int count =  (int) await com.ExecuteScalarAsync();
            if (count > 0)
            {
                return Conflict(new ErrorResponseDto("Lekarz ma już zaplanowaną wizytę w tym terminie."));
            }
            
            string insert = @"
                              INSERT INTO  Appointments (IdPatient, IdDoctor, Status, AppointmentDate, Reason)
                              VALUES (@PatientId, @DoctorId, 'Scheduled', @AppointmentDate, @Reason)";
            
            await using var insertCom =  new SqlCommand(insert, con);
            
            insertCom.Parameters.AddWithValue("@PatientId", request.PatientId);
            insertCom.Parameters.AddWithValue("@DoctorId", request.DoctorId);
            insertCom.Parameters.AddWithValue("@AppointmentDate", request.AppointmentDate);
            insertCom.Parameters.AddWithValue("@Reason", request.Reason);
            
            await insertCom.ExecuteNonQueryAsync();
            return Created("", null);
        }

        [HttpPut("{idAppointment:int}")]
        public async Task<IActionResult> UpdateAppointment(int idAppointment, UpdateAppointmentRequestDto request)
        {
            await using var con = new SqlConnection(_configuration.GetConnectionString("DefaultConnection"));
            await con.OpenAsync();

            string idA = "SELECT COUNT(*) FROM APPOINTMENTS WHERE IDAPPOINTMENT = @IdAppointment";
            await using var comIdA = new SqlCommand(idA, con);
            comIdA.Parameters.AddWithValue("@IdAppointment", idAppointment);
            
            int app = (int)await comIdA.ExecuteScalarAsync();
            if (app == 0)
            {
                return NotFound(new ErrorResponseDto($"Wizyta o id:  {idAppointment} nie istnieje"));
            }
            
            string isActive = @"SELECT
                (SELECT COUNT(*) FROM Patients WHERE IdPatient = @PatientId AND IsActive = 1) AS PatientActive,
                (SELECT COUNT(*) FROM Doctors WHERE IdDoctor = @DoctorId AND IsActive = 1) AS DoctorActive";
            await using var comActive = new SqlCommand(isActive, con);
            comActive.Parameters.AddWithValue("@PatientId", request.PatientId);
            comActive.Parameters.AddWithValue("@DoctorId", request.DoctorId);
            
            await using (var reader = await comActive.ExecuteReaderAsync())
            {
                if (await reader.ReadAsync())
                {
                    int patientActive = (int)reader["PatientActive"];
                    int doctorActive = (int)reader["DoctorActive"];

                    if (patientActive == 0)
                    {
                        return BadRequest(new ErrorResponseDto("Pacjent nie istnieje lub jest nieaktywny."));
                    }

                    if (doctorActive == 0)
                    {
                        return BadRequest(new ErrorResponseDto("Doktor nie istnieje lub jest nieaktywny."));
                    }
                }
            }
            
            var statuses = new [] {"Scheduled", "Completed", "Cancelled"};
            if (!statuses.Contains(request.Status))
            {
                return BadRequest(
                    new ErrorResponseDto("Niepoprawny status. Dozwolone statusy to : Scheduled, Completed, Cancelled"));
            }

            string statusSql = "SELECT STATUS FROM APPOINTMENTS WHERE IDAPPOINTMENT = @IDAppointment";
            await using var comStatus = new  SqlCommand(statusSql, con);
            comStatus.Parameters.AddWithValue("@IDAppointment", idAppointment);
            string currentStatus = (string)await comStatus.ExecuteScalarAsync();
            if (currentStatus == "Completed")
            {
                return BadRequest(new ErrorResponseDto("Nie można edytować wizyty, która została już zakończona"));
            }
            
            string changeDate = @"SELECT COUNT(*) FROM APPOINTMENTS 
                                   WHERE IDDOCTOR = @DoctorId
                                   AND DATEDIFF(minute, AppointmentDate, @AppointmentDate) = 0
                                   AND IDAPPOINTMENT != @CurentIdAppointment";
            await using var comDate = new SqlCommand(changeDate, con);
            comDate.Parameters.AddWithValue("@CurentIdAppointment", idAppointment);
            comDate.Parameters.AddWithValue("@DoctorId", request.DoctorId);
            comDate.Parameters.AddWithValue("@AppointmentDate", request.AppointmentDate);
            
            int count = (int) await comDate.ExecuteScalarAsync();
            if (count > 0)
            {
                return Conflict(new ErrorResponseDto("Lekarz ma już zajęty ten termin przez inną wizytę."));
            }
            
            string updateSql = @"UPDATE APPOINTMENTS
                                SET IDPATIENT = @PatientId,
                                    IDDOCTOR = @DoctorId,
                                    APPOINTMENTDATE = @AppointmentDate,
                                    STATUS = @Status,
                                    REASON = @Reason,
                                    INTERNALNOTES = @InternalNotes
                                WHERE IDAPPOINTMENT = @IdAppointment";
            
            await using var updateCom = new SqlCommand(updateSql, con);
            updateCom.Parameters.AddWithValue("@IdAppointment", idAppointment);
            updateCom.Parameters.AddWithValue("@PatientId", request.PatientId);
            updateCom.Parameters.AddWithValue("@DoctorId", request.DoctorId);
            updateCom.Parameters.AddWithValue("@Status", request.Status);
            updateCom.Parameters.AddWithValue("@AppointmentDate", request.AppointmentDate);
            updateCom.Parameters.AddWithValue("@Reason", request.Reason);
            updateCom.Parameters.AddWithValue("@InternalNotes", request.InternalNotes);

            await updateCom.ExecuteNonQueryAsync();
            return NoContent();
        }

        [HttpDelete("{idAppointment:int}")]
        public async Task<IActionResult> DeleteAppointment(int idAppointment)
        {
            await using var con = new SqlConnection(_configuration.GetConnectionString("DefaultConnection"));
            await con.OpenAsync();
            
            
            string statusSql = "SELECT STATUS FROM APPOINTMENTS WHERE IDAPPOINTMENT = @IDAppointment";
            await using var comStatus = new  SqlCommand(statusSql, con);
            comStatus.Parameters.AddWithValue("@IDAppointment", idAppointment);
            string currentStatus = (string)await comStatus.ExecuteScalarAsync();
            if (currentStatus == "Completed")
            {
                return BadRequest(new ErrorResponseDto("Nie można edytować wizyty, która została już zakończona"));
            }
            
            string sql = "DELETE FROM Appointments WHERE IdAppointment = @IdAppointment";
            await using var com = new SqlCommand(sql, con);
            com.Parameters.AddWithValue("@IdAppointment", idAppointment);
            
            int rowsAffected = await com.ExecuteNonQueryAsync();

            if (rowsAffected == 0)
            {
                return NotFound(new ErrorResponseDto($"Wizyta o ID {idAppointment} nie istnieje."));
            }
            return NoContent();
        }
    }
    
}
