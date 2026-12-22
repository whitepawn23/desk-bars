# Desarrollo de Desk Bars

## Compilar y ejecutar

Usa Windows y el SDK de .NET que corresponda al marco de destino de [DesktopBars.csproj](../DesktopBars.csproj). Para abrir el panel se necesita el entorno de ejecución de Microsoft Edge WebView2. [Descargar el SDK de .NET](https://dotnet.microsoft.com/es-es/download) · [Descargar WebView2](https://developer.microsoft.com/es-es/microsoft-edge/webview2/#download-section)

Desde la raíz del repositorio, compila en configuración de distribución.

```powershell
dotnet build .\DesktopBars.csproj -c Release
```

Para empaquetar una distribución local autocontenida para Windows x64, usa este comando.

```powershell
dotnet publish .\DesktopBars.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o .\dist
```

Ejecuta `dist\DesktopBars.exe`. Conserva todo el contenido publicado junto al ejecutable, incluidas las carpetas `Ui`, `Widgets` y `WidgetCompiler`. Cierra la aplicación antes de reemplazar una publicación en uso. Si `dist\Widgets` contiene archivos personales, protégelos al actualizar el paquete.

Para verificar el empaquetado en una carpeta independiente, publica en una ruta temporal.

```powershell
$deskBarsOutput = Join-Path $env:TEMP ('DeskBars-' + [guid]::NewGuid().ToString('N'))
dotnet publish .\DesktopBars.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o $deskBarsOutput
```

## Contrato de las extensiones

Para empezar desde el panel, abre **Biblioteca de widgets** y elige **Nuevo widget**. Desk Bars crea un archivo C# editable en la carpeta `Widgets` de la aplicación en ejecución. Implementa una clase pública y concreta con constructor público sin parámetros. [Contrato de IDeskBarsWidget](../WidgetSdk/IDeskBarsWidget.cs)

| Miembro | Responsabilidad |
| --- | --- |
| `Id` | Identificador único y estable para la configuración y las asignaciones. |
| `Name` | Nombre visible en la biblioteca y título predeterminado de la ficha. |
| `Presentation` | Define las vistas detallada y compacta. Usa `WidgetPresentation.Standard` cuando basten las regiones compartidas. |
| `ReadAsync` | Obtiene los datos y devuelve un `WidgetReading` con el valor y sus detalles. |

Declara `Description`, `Category` y `Tooltip` para ajustar el texto de la biblioteca y de la ficha según corresponda. Conserva el identificador al cambiar el nombre visible o el nombre del archivo.

### Lectura y carga

El anfitrión programa las lecturas automáticas según `Refresh`. `WidgetContext` entrega la hora de la invocación y los ajustes validados. Propaga el token de cancelación, usa tiempos de espera finitos para las solicitudes y libera los recursos propios cuando se descargue el complemento.

Si declaras `ReportsDataRequests`, usa `context.BeginDataRequest()` en un bloque `using` alrededor de cada operación real de lectura. Devuelve directamente un resultado disponible en caché. Usa `RetryAfter` cuando la fuente indique cuándo se puede volver a intentar. [Contrato de lectura](../WidgetSdk/WidgetReading.cs)

### Presentación y opciones

La vista detallada organiza encabezado, cuerpo y pie en vertical. La compacta combina el encabezado y el cuerpo en una fila. Puedes omitir regiones según el contenido. El ancho configurable modifica el cuerpo y las regiones vinculadas a él. Las funciones que crean los elementos WPF se ejecutan en el hilo de interfaz y reciben un `IWidgetRenderContext`. [Contrato de presentación](../WidgetSdk/WidgetPresentation.cs)

Con `IsConfigurable` y `Settings` declaras campos que el panel representa, valida y guarda. Usa `context.Parameter<T>` para leer su valor. Para widgets automáticos configurables con varias asignaciones, `SettingsPerBar` separa las instancias y `PerInstance` marca los campos propios de cada una. Las opciones consultadas al abrir un selector pueden depender de otro campo mediante `WidgetSettingLookup.DependsOn`.

Cuando la operación deba comenzar por interacción, declara `ClickAction`. Su contrato recibe progreso y cancelación y devuelve un resultado. Los avisos pueden usar `WidgetReading.Notification`; cuando continúan entre lecturas, el conjunto de `NotificationItems` identifica sus elementos. `Activity` permite distinguir elementos nuevos dentro de una fuente a partir de identificadores estables. [Acciones](../WidgetSdk/WidgetAction.cs) · [Lecturas y notificaciones](../WidgetSdk/WidgetReading.cs)

### Archivos, dependencias y recursos

- El catálogo reconoce archivos `.cs`, `.widget.json` y `.widget.dll` en la carpeta `Widgets` junto al ejecutable.
- Roslyn usa las referencias de `WidgetCompiler/` y el SDK de Desk Bars. Un archivo C# puede incluir un archivo compartido de `Widgets/shared/` mediante la directiva `// deskbars:include Nombre.cs` en la primera línea.
- Las dependencias administradas de un complemento compilado se colocan junto a su archivo `.widget.dll`.
- Las definiciones JSON usan un objeto `source` cuyo `type` puede ser `text`, `clock` o `file`. La fuente `file` lee un archivo de datos JSON en la misma carpeta. [Lector de definiciones JSON](../WidgetRuntime/FileWidget.cs)
- Los PNG están en `Widgets/assets/img/<nombre del archivo sin sufijo>/`. Usa `IconFile` para el ícono predeterminado e `IconFiles` para declarar las alternativas que una lectura puede seleccionar. [Carga de complementos y recursos](../WidgetRuntime/WidgetFactory.cs)

Los complementos se ejecutan en el proceso de Desk Bars con los permisos del usuario de Windows. Carga código y dependencias de fuentes de confianza.

## Verificar cambios

- Para cambios de interfaz, verifica la navegación con teclado, los mensajes entre el panel y WPF y el guardado al reabrir la aplicación.
- Para cambios de tamaño o posición, revisa la barra flotante y ambos bordes del monitor, distintos niveles de escala y el comportamiento en pantallas con diferente DPI.
- Para extensiones, comprueba las vistas detallada y compacta, los errores de configuración, la cancelación y las fuentes de datos no disponibles.
- Para cambios de empaquetado, verifica que el ejecutable abra el panel y que el catálogo pueda cargar complementos desde la carpeta publicada.

Consulta la [arquitectura de Desk Bars](architecture.md) y la [guía de la biblioteca](widgets.md).
