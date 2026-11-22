//!HOOK MAIN
//!BIND HOOKED
//!DESC abrcap render stress: 1024-tap blur

vec4 hook() {
    vec4 sum = vec4(0.0);
    for (int y = -16; y < 16; y++) {
        for (int x = -16; x < 16; x++) {
            sum += HOOKED_tex(HOOKED_pos + vec2(x, y) * HOOKED_pt);
        }
    }
    return sum / 1024.0;
}
