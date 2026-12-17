import * as THREE from 'three';

// A very small 3x3 soften pass. It takes the edge off subpixel shimmer and minor
// rasterization artifacts without turning the scene into a blurry image.
export const softBeautyGLSL = `
vec3 softBeauty(vec2 uv, vec2 texel) {
  vec2 d = texel * 0.75;
  vec3 color = texture2D(beauty, uv).rgb * 0.272;
  color += (texture2D(beauty, uv + vec2(d.x, 0.0)).rgb +
            texture2D(beauty, uv - vec2(d.x, 0.0)).rgb +
            texture2D(beauty, uv + vec2(0.0, d.y)).rgb +
            texture2D(beauty, uv - vec2(0.0, d.y)).rgb) * 0.125;
  color += (texture2D(beauty, uv + d).rgb +
            texture2D(beauty, uv - d).rgb +
            texture2D(beauty, uv + vec2(d.x, -d.y)).rgb +
            texture2D(beauty, uv + vec2(-d.x, d.y)).rgb) * 0.057;
  return color;
}`;

// Both habitats render linear HDR color and depth, then composite once to the display.
export function createPostprocessing(camera, { samples = 4, uniforms = {}, fragmentShader }) {
  const target = new THREE.WebGLRenderTarget(1, 1, { type: THREE.HalfFloatType, samples });
  target.depthTexture = new THREE.DepthTexture(1, 1, THREE.UnsignedIntType);
  const scene = new THREE.Scene();
  const postCamera = new THREE.OrthographicCamera(-1, 1, 1, -1, 0, 1);
  const material = new THREE.ShaderMaterial({
    uniforms: {
      beauty: { value: target.texture },
      depth: { value: target.depthTexture },
      size: { value: new THREE.Vector2() },
      nearFar: { value: new THREE.Vector2(camera.near, camera.far) },
      aoRadiusScale: { value: 1 },
      ...uniforms,
    },
    depthTest: false,
    depthWrite: false,
    vertexShader: `varying vec2 vUv;void main(){vUv=uv;gl_Position=vec4(position.xy,0.,1.);}`,
    fragmentShader,
  });
  scene.add(new THREE.Mesh(new THREE.PlaneGeometry(2, 2), material));
  return { target, post: material, postScene: scene, postCamera };
}
