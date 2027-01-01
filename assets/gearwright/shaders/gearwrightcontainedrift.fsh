#version 330 core
in vec2 plane;
out vec4 outColor;
uniform sampler2D primaryFb;
uniform sampler2D depthTex;
uniform vec2 invFrameSize;
uniform float counter;
uniform int hasScene;
uniform int creative;
void main() {
    vec2 screen = gl_FragCoord.xy * invFrameSize;
    vec2 pixelSize = max(fwidth(plane), vec2(0.001));
    // Occlude the ring against the unwarped scene. AfterBlit has a different
    // depth target from the one used to draw the workshop.
    if (hasScene != 0 && texture(depthTex, screen).r + 0.000001 < gl_FragCoord.z) discard;
    float r = length(plane);
    float angle = r < 0.00001 ? 0.0 : atan(plane.y, plane.x);
    angle += 0.14*sin(6.0*r - 2.0*counter + sin(4.0*angle + counter));
    float spoke = sin(21.0*angle + counter) + 0.74*sin(39.0*angle - 2.0*counter)
                + 0.32*sin(77.0*angle + 3.0*counter);
    float seam = r - (0.58 + 0.084*sin(5.0*angle + counter) + 0.125*spoke);
    float opacity = clamp((0.09-seam)*5.0, 0.0, 1.0) * clamp((1.0-r)*9.0, 0.0, 1.0);
    if (opacity <= 0.0) discard;

    // Keep the displacement proportional to the projected opening, including
    // as it decays. Never pull a foreground block into the view through it.
    // A long, travelling bend moves whole silhouettes. Finer waves run
    // across the bent surface, stretching individual texels in both axes.
    vec2 swell = sin(plane.yx * vec2(6.7, 5.2) + counter*vec2(1.7,-1.2)
                   + 0.8*sin(plane * 4.0 - counter));
    vec2 bent = plane + swell * vec2(0.13,0.07);
    vec2 grain = sin(bent.yx * vec2(37.0,29.0) + counter*vec2(-2.6,2.1)
                   + 1.4*sin(bent*17.0 + counter*1.6));
    vec2 warp = bent - plane + grain * vec2(0.021,0.016);
    vec2 offset = warp*invFrameSize / pixelSize;
    vec2 sampleAt = clamp(screen + offset, vec2(0.0), vec2(1.0));
    vec3 scene = vec3(0.24);
    if (hasScene != 0) {
        if (texture(depthTex, sampleAt).r < gl_FragCoord.z) sampleAt = screen;
        scene = texture(primaryFb, sampleAt).rgb;
    }
    // Keep detail visible through the center. The bright rust or enamel
    // belongs mainly to the torn edge of the opening.
    float light = dot(scene, vec3(0.32, 0.58, 0.10));
    vec3 hot = creative != 0 ? vec3(1.0,0.075,0.67) : vec3(1.0,0.30,0.055);
    vec3 tint = creative != 0 ? vec3(1.13,0.54,1.08) : vec3(1.16,0.77,0.51);
    vec3 color = mix(scene,vec3(light),0.38) * tint + 0.075*hot;
    color *= clamp(1.0 + 0.22*spoke*r + 0.04*grain.x, 0.48, 1.45);
    float edge = exp(-abs(seam)*18.0)*clamp(0.65+0.4*spoke, 0.0, 1.0);
    color += (hot + vec3(0.04,0.14,0.085))*edge;
    outColor = vec4(color, opacity);
}
