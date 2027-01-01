#ifndef RAVINE_CLOUD_MESH_INCLUDED
#define RAVINE_CLOUD_MESH_INCLUDED

struct CloudVertex
{
    float3 position;
    float depth;
    float3 normal;
    float pad;
};

struct CloudInstance
{
    float4 place;
    float4 shape;
    float4 motion;
};

StructuredBuffer<CloudVertex> _CloudVertices;
StructuredBuffer<CloudInstance> _CloudInstances;
int _CloudVertexStart;
int _CloudVertexStride;
int _CloudInstanceStart;
// xy: way of all the clouds since the build of the instances, z: seconds since it.
float4 _CloudShift;
float4 _CloudEye;
float _CloudLowTop;

float3 CloudBase(CloudInstance cloud)
{
    float2 shift = _CloudShift.xy + cloud.motion.xy * _CloudShift.z;
    return cloud.place.xyz + float3(shift.x, 0.0, shift.y);
}

// Mirrors CloudField.EdgeScale.
float CloudEdgeScale(float3 cloudBase)
{
    return 1.0 - smoothstep(_CloudEye.w * 0.7, max(_CloudEye.w, 1.0), distance(cloudBase.xz, _CloudEye.xz));
}

void CloudTransform(uint vid, CloudInstance cloud, float scale, out float3 positionWS, out float3 normalWS, out float depth)
{
    CloudVertex v = _CloudVertices[_CloudVertexStart + (int)cloud.shape.z * _CloudVertexStride + (int)vid];
    float3 size = float3(cloud.place.w, cloud.shape.x, cloud.place.w) * scale;
    float s, c;
    sincos(cloud.shape.y, s, c);

    float3 local = v.position * size;
    float3 normal = normalize(v.normal / max(size, 1e-3));
    positionWS = CloudBase(cloud) + float3(c * local.x - s * local.z, local.y, s * local.x + c * local.z);
    normalWS = float3(c * normal.x - s * normal.z, normal.y, s * normal.x + c * normal.z);
    depth = v.depth;
}

#endif
