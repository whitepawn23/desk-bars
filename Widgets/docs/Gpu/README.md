# GPU

Muestra el porcentaje de uso del motor de gráficos con mayor actividad entre los motores que reporta Windows. El detalle indica el tipo de motor y la cantidad de motores con datos.

En la **Biblioteca de widgets**, abre el engranaje de **GPU** para cambiar **Actualizar cada**. El intervalo inicial es de 1 segundo y admite de 1 a 60 segundos.

La implementación lee los contadores de motores gráficos de Windows. El nombre del adaptador es orientativo y se obtiene de los metadatos de pantalla. Si Windows no entrega muestras válidas, el valor principal queda en `—`.

**Identificador** `gpu` · [Código fuente](../../Gpu.cs)
