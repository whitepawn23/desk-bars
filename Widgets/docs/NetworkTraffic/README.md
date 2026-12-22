# Tráfico de red

Suma las tasas de descarga y subida de los adaptadores de red medidos por Windows. La vista detallada conserva series separadas de ambas direcciones con hasta 30 muestras. El detalle muestra las tasas y los picos recientes por dirección.

En la **Biblioteca de widgets**, abre el engranaje de **Tráfico de red** para cambiar **Actualizar cada**. El intervalo inicial es de 1 segundo y admite de 1 a 60 segundos.

La medición compara los contadores de bytes entre muestras. El widget necesita una referencia inicial y toma otra si cambia el conjunto de adaptadores activos. Excluye las interfaces de bucle local y los túneles. La tasa se expresa en B/s, KiB/s o MiB/s según su magnitud.

**Identificador** `network-traffic` · [Código fuente](../../NetworkTraffic.cs)
