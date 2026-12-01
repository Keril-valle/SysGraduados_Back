# registro-manual-graduados Specification

## Purpose

Permitir a Registro incorporar titulaciones al expediente de una persona nueva o ya registrada, con integridad académica y resultados consultables en el sistema público.

## Requirements

### Requirement: Escritura autorizada

La API SHALL reservar `POST /api/graduados` al operador y admitir un cuerpo JSON con uno de dos destinos, `persona` nueva o `idPersona` existente, y entre 1 y 20 titulaciones.

#### Scenario: Solicitud sin permiso

- **WHEN** se omite la credencial de operador o se presenta una credencial inválida o de revisor únicamente
- **THEN** la API responde 401 sin consultar ni revelar la existencia de la persona y sin introducir cambios.

#### Scenario: Destino o cantidad inválidos

- **WHEN** se envían ambos destinos, ninguno, un identificador no positivo, una colección vacía, un elemento nulo o más de 20 titulaciones
- **THEN** la API devuelve 400 con el campo correspondiente.

### Requirement: Identidad de la persona

La API SHALL requerir cédula costarricense, nombre y primer apellido para el alta inicial. La identidad se resuelve por tipo configurado y cédula canónica de nueve dígitos ASCII con sus ceros iniciales. El segundo apellido es opcional.

#### Scenario: Cédula con separadores

- **WHEN** el operador da de alta una persona nueva con la cédula sintética `0-0123-4567`
- **THEN** el número se guarda como `001234567` y una solicitud posterior con la cédula compacta y el mismo tipo reconoce la misma identidad.

#### Scenario: Datos inválidos o nombres compuestos

- **WHEN** se usan nombres como `María José`, `Muñoz`, `D’Ávila` o `Ana-María`
- **THEN** se conservan sus letras, acentos y separadores internos válidos.
- **WHEN** la cédula lleva letras, o un nombre obligatorio está vacío, excede 256 unidades UTF-16 o contiene dígitos, controles, marcado o signos ajenos a un nombre
- **THEN** se devuelve 400 con el campo afectado.

#### Scenario: Contactos opcionales

- **WHEN** se omiten correo, teléfonos, carné, sexo registrado o país
- **THEN** el alta es válida si se cumplen los demás requisitos.
- **WHEN** se proporciona un correo inválido, un teléfono inválido o un país ajeno al catálogo
- **THEN** se devuelve 400 con el campo afectado. Dos formatos válidos del mismo teléfono se guardan una sola vez.

### Requirement: Expediente existente

La API SHALL permitir agregar titulaciones por `idPersona` preservando los datos del expediente, incluso si proviene del histórico de Excel.

#### Scenario: Cédula existente en el modo de alta inicial

- **WHEN** se intenta crear una persona cuya identidad ya existe, aun si los nombres coinciden
- **THEN** se devuelve 409 con el código `persona_existente` y el `idPersona` para que el operador verifique el expediente. Se conservan los títulos y los datos previos.

#### Scenario: Selección explícita de un expediente

- **WHEN** el operador envía un `idPersona` existente y una titulación válida y nueva
- **THEN** se añade al mismo expediente y se responde 201. Un identificador positivo inexistente devuelve 404.

### Requirement: Oferta académica y fecha civil

La API SHALL recibir por titulación un `codigoTitulo` de oferta existente y una `fechaJuramentacion` real en formato `yyyy-MM-dd`, hasta la fecha actual de Costa Rica inclusive. La oferta determina la unidad, el título, el grado y la carrera.

#### Scenario: Independencia de idioma y zona horaria

- **WHEN** dos clientes con configuraciones regionales diferentes envían `2024-02-29`
- **THEN** ambos representan el 29 de febrero y el buscador devuelve la misma fecha civil.

#### Scenario: Oferta o fecha inválida

- **WHEN** la segunda titulación contiene una oferta desconocida, una fecha ambigua, una fecha imposible, una fecha futura o una fecha con hora o desplazamiento
- **THEN** la respuesta 400 identifica el campo, por ejemplo `titulaciones[1].fechaJuramentacion`, y la solicitud completa queda sin efecto.

### Requirement: Confirmación atómica y control de duplicados

La API SHALL confirmar juntos la persona nueva, sus contactos y todas sus titulaciones. El alta manual reconoce una coincidencia por persona, código de oferta y día de juramentación en cualquier estado u origen.

#### Scenario: Alta completa visible

- **WHEN** se confirma una persona nueva con dos titulaciones válidas distintas
- **THEN** se responde 201 con `idPersona`, `personaCreada` verdadero y los dos `idsTitulaciones` en el orden solicitado. Ambas quedan VIGENTES, con origen `manual`. El buscador las devuelve y el resumen histórico aumenta en dos titulaciones y una persona.

#### Scenario: Coincidencia interna o en la base

- **WHEN** la solicitud repite el mismo evento dentro de su lista
- **THEN** devuelve 400 indicando el elemento repetido.
- **WHEN** al agregar a una persona existente uno de los eventos coincide con un registro manual o histórico
- **THEN** devuelve 409 con el código `titulacion_existente` sin guardar los demás eventos. El historial previo y los lotes de Excel conservan sus datos.

#### Scenario: Dos operadores o reenvío tras una desconexión

- **WHEN** dos solicitudes manuales válidas e idénticas compiten o el cliente reenvía después de perder la respuesta de un alta confirmada
- **THEN** se confirma una sola alta, el segundo intento devuelve 409 y la consulta pública muestra una sola copia de cada evento. Una operación interrumpida antes de la confirmación deja cero escrituras parciales.

### Requirement: Respuestas y diagnósticos seguros

La API SHALL devolver JSON y errores de validación por campo con mensajes en español. Los diagnósticos operativos solo incluirán metadatos como código de resultado, identificador de correlación, número de títulos y duración.

#### Scenario: Entrada con marcado o caracteres de control

- **WHEN** un campo de texto recibe marcado HTML o controles no admitidos
- **THEN** se devuelve 400 con el nombre del campo y un motivo fijo. Se excluyen de la respuesta el valor rechazado y los detalles de SQL. Los registros de la API excluyen cuerpos, credenciales, cédulas y datos de contacto.

### Requirement: Rendimiento verificable del alta

El alta SHALL satisfacer en el entorno de referencia del diseño un p95 HTTP de hasta 250 ms para una titulación y 500 ms para veinte en serie, con las altas exitosas confirmadas en SQL.

#### Scenario: Medición repetible

- **WHEN** se ejecuta el protocolo de carga sobre una base de prueba precargada con volumen comparable al histórico
- **THEN** el informe separa muestras por escenario e indica p50, p95, máximo, solicitudes por segundo, estados HTTP y cantidades persistidas. Los conflictos esperados se contabilizan aparte de los éxitos.
