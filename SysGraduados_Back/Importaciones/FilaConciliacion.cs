namespace SysGraduados_Back.Importaciones;

public sealed record FilaConciliacion(int? Anio, string Grado, int FilasExcel, int Rechazadas,
    int TitulacionesVigentes, int? ReferenciaOds, int? DiferenciaOdsExcel);
