cmake_minimum_required(VERSION 3.21)
project(ms_terminal_native LANGUAGES C RC)

# Recompile the resources whenever the embedded source or artwork changes.
set(resource_script "${CMAKE_CURRENT_BINARY_DIR}/embedded-resources.rc")
add_custom_command(
    OUTPUT "${resource_script}"
    COMMAND "${CMAKE_COMMAND}" -E copy "${CMAKE_CURRENT_SOURCE_DIR}/terminal.rc" "${resource_script}"
    DEPENDS "${CMAKE_CURRENT_SOURCE_DIR}/terminal.rc" "${CMAKE_CURRENT_SOURCE_DIR}/terminal.c"
            "${CMAKE_CURRENT_SOURCE_DIR}/app.manifest" "${CMAKE_CURRENT_SOURCE_DIR}/../assets/ai-engineering-lab.png"
            "${CMAKE_CURRENT_SOURCE_DIR}/../assets/agentic-ai.png" "${CMAKE_CURRENT_SOURCE_DIR}/../assets/paperzone.png"
            "${CMAKE_CURRENT_SOURCE_DIR}/../assets/metriczone.png"
    VERBATIM
)

add_executable(ms_terminal WIN32 terminal.c render.c settings.c "${resource_script}")
target_compile_features(ms_terminal PRIVATE c_std_17)
target_compile_definitions(ms_terminal PRIVATE UNICODE _UNICODE WINVER=0x0A00 _WIN32_WINNT=0x0A00 COBJMACROS)
target_include_directories(ms_terminal PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}" "${CMAKE_CURRENT_SOURCE_DIR}/../assets")
target_link_libraries(ms_terminal PRIVATE comctl32 gdi32 msimg32 ole32 runtimeobject shell32 user32 uuid windowscodecs)
set_target_properties(ms_terminal PROPERTIES OUTPUT_NAME "M's terminal" SUFFIX ".scr")

if(MSVC)
    set_property(TARGET ms_terminal PROPERTY MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
    target_compile_options(ms_terminal PRIVATE "$<$<COMPILE_LANGUAGE:C>:/W4;/utf-8>")
    target_link_options(ms_terminal PRIVATE /MANIFEST:NO)
endif()
